using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Documents.AddDatasetDocuments;

public sealed record DatasetDocumentInput(
    string? ExternalId,
    string? Title,
    string Text);

public sealed record AddDatasetDocumentsCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    IReadOnlyList<DatasetDocumentInput> Documents) : ICommand<DatasetDocumentBatchResultDto>;

public sealed class AddDatasetDocumentsCommandValidator : AbstractValidator<AddDatasetDocumentsCommand>
{
    public AddDatasetDocumentsCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.Documents)
            .NotNull().WithMessage("A document list is required.")
            .Must(documents => documents is null || documents.Count > 0)
            .WithMessage("At least one document is required.");

        RuleFor(command => command.Documents.Count)
            .InclusiveBetween(1, 500)
            .When(command => command.Documents is not null)
            .WithMessage("A document batch must contain between 1 and 500 documents.");

        RuleForEach(command => command.Documents)
            .SetValidator(new DatasetDocumentInputValidator());
    }
}

public sealed class DatasetDocumentInputValidator : AbstractValidator<DatasetDocumentInput>
{
    public DatasetDocumentInputValidator()
    {
        RuleFor(document => document.Text)
            .NotEmpty().WithMessage("Document text is required.")
            .MaximumLength(DatasetDocument.TextMaxLength)
            .WithMessage(
                $"Document text cannot be longer than {DatasetDocument.TextMaxLength} characters.");

        RuleFor(document => document.ExternalId)
            .MaximumLength(DatasetDocument.ExternalIdMaxLength)
            .WithMessage(
                $"A document external id cannot be longer than {DatasetDocument.ExternalIdMaxLength} characters.");

        RuleFor(document => document.Title)
            .MaximumLength(DatasetDocument.TitleMaxLength)
            .WithMessage(
                $"A document title cannot be longer than {DatasetDocument.TitleMaxLength} characters.");
    }
}

public sealed class AddDatasetDocumentsCommandHandler
    : IRequestHandler<AddDatasetDocumentsCommand, DatasetDocumentBatchResultDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public AddDatasetDocumentsCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetDocumentRepository documents,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _documents = documents;
        _activity = activity;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetDocumentBatchResultDto> Handle(
        AddDatasetDocumentsCommand request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        if (request.Documents is null || request.Documents.Count is < 1 or > 500)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Documents"] = ["A document batch must contain between 1 and 500 documents."]
            });
        }

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var (project, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
                    request.ProjectId,
                    request.DatasetId,
                    includeDeleted: false,
                    DatasetOperation.AddDocument,
                    "You are not allowed to add documents to this dataset version.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                var version = await DatasetAuthorization.RequireVersionAsync(
                    _versions, dataset.Id, request.VersionNumber, ct);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);
                DatasetAuthorization.EnsureVersionDraft(version);

                var documents = new List<DatasetDocument>(request.Documents.Count);

                foreach (var input in request.Documents)
                {
                    if (input is null)
                    {
                        throw new RequestValidationException(new Dictionary<string, string[]>
                        {
                            ["Documents"] = ["Each document entry must contain text."]
                        });
                    }

                    documents.Add(DatasetDocument.Create(
                        version.Id,
                        input.Text,
                        input.ExternalId,
                        input.Title));
                }

                var duplicate = documents
                    .Where(document => document.ExternalId is not null)
                    .GroupBy(document => document.ExternalId!, StringComparer.Ordinal)
                    .FirstOrDefault(group => group.Count() > 1);

                if (duplicate is not null)
                {
                    throw new ConflictException(
                        $"Document external id '{duplicate.Key}' is used more than once in this batch.");
                }

                foreach (var document in documents.Where(document => document.ExternalId is not null))
                {
                    if (await _documents.ExternalIdExistsAsync(
                            version.Id, document.ExternalId!, excludeDocumentId: null, ct))
                    {
                        throw new ConflictException(
                            $"A document with external id '{document.ExternalId}' already exists in this version.");
                    }
                }

                await _documents.AddRangeAsync(documents, ct);

                version.RegisterContentChange();
                await _versions.UpdateAsync(version, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DocumentsAdded,
                        $"Version {version.VersionNumber} of dataset '{dataset.Name}' received {documents.Count} document(s).",
                        _clock.UtcNow),
                    ct);

                return new DatasetDocumentBatchResultDto(
                    documents.Count,
                    documents.Select(document => document.Id).ToArray());
            },
            cancellationToken);
    }
}
