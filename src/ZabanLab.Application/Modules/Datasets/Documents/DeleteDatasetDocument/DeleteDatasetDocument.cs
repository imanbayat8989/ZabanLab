using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Documents.DeleteDatasetDocument;

public sealed record DeleteDatasetDocumentCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid DocumentId) : ICommand<Unit>;

public sealed class DeleteDatasetDocumentCommandValidator : AbstractValidator<DeleteDatasetDocumentCommand>
{
    public DeleteDatasetDocumentCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.DocumentId)
            .NotEmpty().WithMessage("A document identifier is required.");
    }
}

public sealed class DeleteDatasetDocumentCommandHandler
    : IRequestHandler<DeleteDatasetDocumentCommand, Unit>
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

    public DeleteDatasetDocumentCommandHandler(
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

    public async Task<Unit> Handle(
        DeleteDatasetDocumentCommand request,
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
                    DatasetOperation.RemoveDocument,
                    "You are not allowed to remove documents from this dataset version.",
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

                await _documents.RemoveAsync(document, ct);

                version.RegisterContentChange();
                await _versions.UpdateAsync(version, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DocumentRemoved,
                        $"A document was removed from version {version.VersionNumber} of dataset '{dataset.Name}'.",
                        _clock.UtcNow),
                    ct);

                return Unit.Value;
            },
            cancellationToken);
    }
}
