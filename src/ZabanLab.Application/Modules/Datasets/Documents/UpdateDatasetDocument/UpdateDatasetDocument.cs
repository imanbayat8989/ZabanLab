using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Documents.UpdateDatasetDocument;

public sealed record UpdateDatasetDocumentCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid DocumentId,
    string? ExternalId,
    string? Title,
    string Text) : ICommand<DatasetDocumentDto>;

public sealed class UpdateDatasetDocumentCommandValidator : AbstractValidator<UpdateDatasetDocumentCommand>
{
    public UpdateDatasetDocumentCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.DocumentId)
            .NotEmpty().WithMessage("A document identifier is required.");

        RuleFor(command => command.ExternalId)
            .MaximumLength(DatasetDocument.ExternalIdMaxLength)
            .WithMessage(
                $"A document external id cannot be longer than {DatasetDocument.ExternalIdMaxLength} characters.");

        RuleFor(command => command.Title)
            .MaximumLength(DatasetDocument.TitleMaxLength)
            .WithMessage(
                $"A document title cannot be longer than {DatasetDocument.TitleMaxLength} characters.");

        RuleFor(command => command.Text)
            .NotEmpty().WithMessage("Document text is required.")
            .MaximumLength(DatasetDocument.TextMaxLength)
            .WithMessage(
                $"Document text cannot be longer than {DatasetDocument.TextMaxLength} characters.");
    }
}

public sealed class UpdateDatasetDocumentCommandHandler
    : IRequestHandler<UpdateDatasetDocumentCommand, DatasetDocumentDto>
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

    public UpdateDatasetDocumentCommandHandler(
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

    public async Task<DatasetDocumentDto> Handle(
        UpdateDatasetDocumentCommand request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var (project, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
                    request.ProjectId,
                    request.DatasetId,
                    includeDeleted: false,
                    DatasetOperation.UpdateDocument,
                    "You are not allowed to update documents in this dataset version.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                var version = await DatasetAuthorization.RequireVersionAsync(
                    _versions, dataset.Id, request.VersionNumber, ct);

                var document = await _documents.GetByIdAsync(version.Id, request.DocumentId, ct)
                    ?? throw new NotFoundException("Dataset document", request.DocumentId);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);
                DatasetAuthorization.EnsureVersionDraft(version);

                var candidateExternalId = string.IsNullOrWhiteSpace(request.ExternalId)
                    ? null
                    : request.ExternalId.Trim();

                if (candidateExternalId is not null &&
                    candidateExternalId.Length <= DatasetDocument.ExternalIdMaxLength &&
                    await _documents.ExternalIdExistsAsync(
                        version.Id, candidateExternalId, document.Id, ct))
                {
                    throw new ConflictException(
                        $"A document with external id '{candidateExternalId}' already exists in this version.");
                }

                document.Update(request.ExternalId, request.Title, request.Text);

                await _documents.UpdateAsync(document, ct);

                version.RegisterContentChange();
                await _versions.UpdateAsync(version, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DocumentUpdated,
                        $"A document was updated in version {version.VersionNumber} of dataset '{dataset.Name}'.",
                        _clock.UtcNow),
                    ct);

                return document.ToDto();
            },
            cancellationToken);
    }
}
