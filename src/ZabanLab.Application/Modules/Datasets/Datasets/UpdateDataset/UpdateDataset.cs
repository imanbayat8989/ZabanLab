using System.Text.RegularExpressions;
using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.UpdateDataset;

public sealed record UpdateDatasetCommand(
    Guid ProjectId,
    Guid DatasetId,
    string Name,
    string? Description,
    string? LanguageCode) : ICommand<DatasetDto>;

public sealed class UpdateDatasetCommandValidator : AbstractValidator<UpdateDatasetCommand>
{
    private static readonly Regex LanguageCodePattern = new(
        "^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public UpdateDatasetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.Name)
            .NotEmpty().WithMessage("A dataset name is required.")
            .MaximumLength(Dataset.NameMaxLength)
            .WithMessage($"A dataset name cannot be longer than {Dataset.NameMaxLength} characters.");

        RuleFor(command => command.Description)
            .MaximumLength(Dataset.DescriptionMaxLength)
            .WithMessage($"A dataset description cannot be longer than {Dataset.DescriptionMaxLength} characters.");

        RuleFor(command => command.LanguageCode)
            .NotEmpty().WithMessage("A dataset language code is required.")
            .MaximumLength(Dataset.LanguageCodeMaxLength)
            .WithMessage($"A dataset language code cannot be longer than {Dataset.LanguageCodeMaxLength} characters.")
            .Must(BeValidLanguageCode)
            .When(command => !string.IsNullOrWhiteSpace(command.LanguageCode))
            .WithMessage("A dataset language code must be a simple BCP-47 tag such as 'fa' or 'fa-IR'.");
    }

    private static bool BeValidLanguageCode(string? value) =>
        value is not null && LanguageCodePattern.IsMatch(value.Trim());
}

public sealed class UpdateDatasetCommandHandler : IRequestHandler<UpdateDatasetCommand, DatasetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UpdateDatasetCommandHandler(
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

    public async Task<DatasetDto> Handle(UpdateDatasetCommand request, CancellationToken cancellationToken)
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
                    DatasetOperation.UpdateDatasetMetadata,
                    "You are not allowed to update this dataset.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);

                var candidateName = request.Name?.Trim() ?? string.Empty;

                if (candidateName.Length is > 0 and <= Dataset.NameMaxLength &&
                    await _datasets.NameExistsAsync(dataset.ProjectId, candidateName, dataset.Id, ct))
                {
                    throw new ConflictException(
                        $"The project already has a live dataset named '{candidateName}'.");
                }

                var changed = dataset.UpdateMetadata(
                    request.Name ?? string.Empty,
                    request.Description,
                    request.LanguageCode);

                if (changed)
                {
                    await _datasets.UpdateAsync(dataset, ct);

                    await _activity.AddAsync(
                        DatasetActivity.Create(
                            dataset.Id,
                            caller.UserId,
                            DatasetActivityType.DatasetUpdated,
                            $"Dataset '{dataset.Name}' was updated.",
                            _clock.UtcNow),
                        ct);
                }

                var numbers = await _versions.GetVersionNumbersAsync(dataset.Id, ct);

                return dataset.ToDto(numbers.DraftVersionNumber, numbers.LatestPublishedVersionNumber);
            },
            cancellationToken);
    }
}
