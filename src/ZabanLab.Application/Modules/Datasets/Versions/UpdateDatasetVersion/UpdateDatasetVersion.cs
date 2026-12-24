using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.UpdateDatasetVersion;

public sealed record UpdateDatasetVersionCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    string? Description,
    string? Source,
    string? License,
    string? SourceUrl,
    string? Citation) : ICommand<DatasetVersionDto>;

public sealed class UpdateDatasetVersionCommandValidator : AbstractValidator<UpdateDatasetVersionCommand>
{
    public UpdateDatasetVersionCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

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

public sealed class UpdateDatasetVersionCommandHandler
    : IRequestHandler<UpdateDatasetVersionCommand, DatasetVersionDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UpdateDatasetVersionCommandHandler(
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
        UpdateDatasetVersionCommand request,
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
                    DatasetOperation.UpdateDraftVersionMetadata,
                    "You are not allowed to update this dataset version.",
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

                var changed = version.UpdateMetadata(
                    request.Description,
                    request.Source,
                    request.License,
                    request.SourceUrl,
                    request.Citation);

                if (changed)
                {
                    await _versions.UpdateAsync(version, ct);

                    await _activity.AddAsync(
                        DatasetActivity.Create(
                            dataset.Id,
                            caller.UserId,
                            DatasetActivityType.VersionMetadataUpdated,
                            $"Version {version.VersionNumber} metadata was updated for dataset '{dataset.Name}'.",
                            _clock.UtcNow),
                        ct);
                }

                var statistics = await _versions.GetStatisticsAsync(version.Id, ct);
                return version.ToDto(statistics);
            },
            cancellationToken);
    }
}
