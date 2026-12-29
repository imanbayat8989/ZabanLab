using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.ValidateDatasetVersion;

public sealed record ValidateDatasetVersionCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber) : ICommand<DatasetValidationRunDto>;

public sealed class ValidateDatasetVersionCommandValidator : AbstractValidator<ValidateDatasetVersionCommand>
{
    public ValidateDatasetVersionCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");
    }
}

public sealed class ValidateDatasetVersionCommandHandler
    : IRequestHandler<ValidateDatasetVersionCommand, DatasetValidationRunDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IDatasetAssetRepository _assets;
    private readonly IDatasetValidationRepository _validation;
    private readonly IDatasetActivityRepository _activity;
    private readonly IFileStorage _storage;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ValidateDatasetVersionCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetDocumentRepository documents,
        IDatasetAssetRepository assets,
        IDatasetValidationRepository validation,
        IDatasetActivityRepository activity,
        IFileStorage storage,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _documents = documents;
        _assets = assets;
        _validation = validation;
        _activity = activity;
        _storage = storage;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetValidationRunDto> Handle(
        ValidateDatasetVersionCommand request,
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
                    DatasetOperation.RunValidation,
                    "You are not allowed to run validation for this dataset version.",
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

                var documents = await _documents.ListByVersionAsync(version.Id, ct);
                var assets = await _assets.ListByVersionAsync(version.Id, ct);
                var outcome = await DatasetVersionValidationEngine.ValidateAsync(
                    dataset,
                    version,
                    documents,
                    assets,
                    _storage,
                    ct);

                var runNumber = await _validation.GetNextRunNumberAsync(version.Id, ct);
                var runAt = _clock.UtcNow;
                var run = DatasetValidationRun.Create(
                    version.Id,
                    runNumber,
                    version.ContentRevision,
                    outcome.DocumentCount,
                    outcome.AssetCount,
                    outcome.TotalCharacterCount,
                    outcome.ErrorCount,
                    outcome.WarningCount,
                    runAt,
                    caller.UserId);

                var storedIssues = outcome.Issues
                    .Take(DatasetValidationRun.StoredIssueLimit)
                    .Select(issue => DatasetValidationIssue.Create(
                        run.Id,
                        issue.Severity,
                        issue.Code,
                        issue.Message,
                        issue.DocumentId,
                        issue.AssetId))
                    .ToArray();

                await _validation.AddAsync(run, storedIssues, ct);

                var activityType = run.Status == ValidationRunStatus.Passed
                    ? DatasetActivityType.ValidationPassed
                    : DatasetActivityType.ValidationFailed;

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        activityType,
                        $"Validation run {run.RunNumber} {run.Status.ToString().ToLowerInvariant()} for version {version.VersionNumber} of dataset '{dataset.Name}' with {run.ErrorCount} error(s) and {run.WarningCount} warning(s).",
                        runAt),
                    ct);

                return run.ToDto(storedIssues);
            },
            cancellationToken);
    }
}
