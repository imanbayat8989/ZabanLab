using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.CreateDatasetVersion;

public sealed record CreateDatasetVersionCommand(
    Guid ProjectId,
    Guid DatasetId,
    string? Description = null,
    string? Source = null,
    string? License = null,
    string? SourceUrl = null,
    string? Citation = null) : ICommand<DatasetVersionDto>;

public sealed class CreateDatasetVersionCommandValidator : AbstractValidator<CreateDatasetVersionCommand>
{
    public CreateDatasetVersionCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.Description)
            .MaximumLength(DatasetVersion.DescriptionMaxLength)
            .WithMessage(
                $"A version description cannot be longer than {DatasetVersion.DescriptionMaxLength} characters.");

        RuleFor(command => command.Source)
            .MaximumLength(DatasetVersion.SourceMaxLength)
            .WithMessage(
                $"A version source cannot be longer than {DatasetVersion.SourceMaxLength} characters.");

        RuleFor(command => command.License)
            .MaximumLength(DatasetVersion.LicenseMaxLength)
            .WithMessage(
                $"A version license cannot be longer than {DatasetVersion.LicenseMaxLength} characters.");

        RuleFor(command => command.SourceUrl)
            .MaximumLength(DatasetVersion.SourceUrlMaxLength)
            .WithMessage(
                $"A version source URL cannot be longer than {DatasetVersion.SourceUrlMaxLength} characters.")
            .Must(DatasetValidationRules.IsValidOptionalHttpUrl)
            .WithMessage("A version source URL must be an absolute http or https URL.");

        RuleFor(command => command.Citation)
            .MaximumLength(DatasetVersion.CitationMaxLength)
            .WithMessage(
                $"A version citation cannot be longer than {DatasetVersion.CitationMaxLength} characters.");
    }
}

public sealed class CreateDatasetVersionCommandHandler
    : IRequestHandler<CreateDatasetVersionCommand, DatasetVersionDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public CreateDatasetVersionCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _activity = activity;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetVersionDto> Handle(
        CreateDatasetVersionCommand request,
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
                    DatasetOperation.CreateVersion,
                    "You are not allowed to create versions for this dataset.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);

                if (await _versions.HasDraftAsync(dataset.Id, ct))
                {
                    throw new ConflictException("This dataset already has a draft version.");
                }

                var latestPublished = await _versions.GetLatestPublishedAsync(dataset.Id, ct);
                var description = request.Description ?? latestPublished?.Description;
                var source = request.Source ?? latestPublished?.Source;
                var license = request.License ?? latestPublished?.License;
                var sourceUrl = request.SourceUrl ?? latestPublished?.SourceUrl;
                var citation = request.Citation ?? latestPublished?.Citation;

                var version = DatasetVersion.CreateDraft(
                    dataset.Id,
                    dataset.LatestVersionNumber + 1,
                    description,
                    source,
                    license,
                    sourceUrl,
                    citation);

                var versionNumber = dataset.AllocateNextVersionNumber();
                var now = _clock.UtcNow;

                await _versions.AddAsync(version, ct);
                await _datasets.UpdateAsync(dataset, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.VersionCreated,
                        $"Version {versionNumber} draft was created for dataset '{dataset.Name}'.",
                        now),
                    ct);

                return version.ToDto(new DatasetVersionStatistics(0, 0, 0));
            },
            cancellationToken);
    }
}
