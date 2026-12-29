using System.Text.RegularExpressions;
using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.CreateDataset;

public sealed record CreateDatasetCommand(
    Guid ProjectId,
    string Name,
    string? Description = null,
    string? LanguageCode = null) : ICommand<DatasetDto>;

public sealed class CreateDatasetCommandValidator : AbstractValidator<CreateDatasetCommand>
{
    private static readonly Regex LanguageCodePattern = new(
        "^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public CreateDatasetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.Name)
            .NotEmpty().WithMessage("A dataset name is required.")
            .MaximumLength(Dataset.NameMaxLength)
            .WithMessage($"A dataset name cannot be longer than {Dataset.NameMaxLength} characters.");

        RuleFor(command => command.Description)
            .MaximumLength(Dataset.DescriptionMaxLength)
            .WithMessage($"A dataset description cannot be longer than {Dataset.DescriptionMaxLength} characters.");

        RuleFor(command => command.LanguageCode)
            .MaximumLength(Dataset.LanguageCodeMaxLength)
            .WithMessage($"A dataset language code cannot be longer than {Dataset.LanguageCodeMaxLength} characters.")
            .Must(BeValidLanguageCode)
            .When(command => !string.IsNullOrWhiteSpace(command.LanguageCode))
            .WithMessage("A dataset language code must be a simple BCP-47 tag such as 'fa' or 'fa-IR'.");
    }

    private static bool BeValidLanguageCode(string? value) =>
        value is not null && LanguageCodePattern.IsMatch(value.Trim());
}

public sealed class CreateDatasetCommandHandler : IRequestHandler<CreateDatasetCommand, DatasetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public CreateDatasetCommandHandler(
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

    public async Task<DatasetDto> Handle(CreateDatasetCommand request, CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var (project, caller) = await DatasetAuthorization.LoadProjectAsync(
                    request.ProjectId,
                    includeDeleted: false,
                    DatasetOperation.CreateDataset,
                    "You are not allowed to create datasets in this project.",
                    _projects,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);

                var dataset = Dataset.Create(
                    project.Id,
                    request.Name,
                    request.Description,
                    request.LanguageCode);

                if (await _datasets.NameExistsAsync(project.Id, dataset.Name, null, ct))
                {
                    throw new ConflictException(
                        $"The project already has a live dataset named '{dataset.Name}'.");
                }

                var versionNumber = dataset.AllocateNextVersionNumber();
                var version = DatasetVersion.CreateDraft(dataset.Id, versionNumber);
                var now = _clock.UtcNow;

                await _datasets.AddAsync(dataset, ct);
                await _versions.AddAsync(version, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DatasetCreated,
                        $"Dataset '{dataset.Name}' was created.",
                        now),
                    ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.VersionCreated,
                        $"Version {version.VersionNumber} draft was created for dataset '{dataset.Name}'.",
                        now),
                    ct);

                return dataset.ToDto(version.VersionNumber, null);
            },
            cancellationToken);
    }
}
