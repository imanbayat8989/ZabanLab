using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.Datasets;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.CreateAnalysisRun;

/// <summary>
/// Requests asynchronous analysis of one Published dataset version.
/// </summary>
public sealed record CreateAnalysisRunCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    string? AnalysisType = null,
    PersianNlpOptions? Options = null) : ICommand<AnalysisRunDto>;

public sealed class CreateAnalysisRunCommandValidator : AbstractValidator<CreateAnalysisRunCommand>
{
    public const string UnsupportedAnalysisTypeMessage =
        "Only the TextPreprocessing analysis type is supported for dataset version analysis.";

    public CreateAnalysisRunCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.AnalysisType)
            .Must(IsSupportedAnalysisType)
            .WithMessage(UnsupportedAnalysisTypeMessage);

        RuleFor(command => command.Options)
            .SetValidator(new PersianNlpOptionsValidator())
            .When(command => command.Options is not null);
    }

    internal static bool IsSupportedAnalysisType(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        string.Equals(
            value.Trim(),
            AnalysisSummarySchema.SupportedAnalysisType,
            StringComparison.OrdinalIgnoreCase);
}

public sealed class CreateAnalysisRunCommandHandler
    : IRequestHandler<CreateAnalysisRunCommand, AnalysisRunDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IAnalysisRunRepository _runs;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public CreateAnalysisRunCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetDocumentRepository documents,
        IAnalysisRunRepository runs,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _documents = documents;
        _runs = runs;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<AnalysisRunDto> Handle(
        CreateAnalysisRunCommand request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        if (!CreateAnalysisRunCommandValidator.IsSupportedAnalysisType(request.AnalysisType))
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["AnalysisType"] = [CreateAnalysisRunCommandValidator.UnsupportedAnalysisTypeMessage]
            });
        }

        var (project, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            includeDeleted: false,
            DatasetOperation.CreateAnalysis,
            "You are not allowed to request analysis for this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        DatasetAuthorization.EnsureProjectAllowsAnalysis(project);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions,
            dataset.Id,
            request.VersionNumber,
            cancellationToken);

        if (version.Status != DatasetVersionStatus.Published)
        {
            throw new ConflictException(
                "Only a published dataset version can be analyzed.");
        }

        var snapshots = await _documents.ListSnapshotsAsync(version.Id, cancellationToken);

        if (snapshots.Count < 1)
        {
            throw new ConflictException(
                "The dataset version contains no eligible documents for analysis.");
        }

        var configuration = AnalysisConfiguration.Create(request.Options ?? new PersianNlpOptions());

        if (await _runs.HasActiveRunAsync(
                version.Id,
                AnalysisType.TextPreprocessing,
                configuration.Hash,
                cancellationToken))
        {
            throw new ConflictException(
                "An active analysis run already exists for this dataset version and configuration.");
        }

        var run = AnalysisRun.Create(
            dataset.ProjectId,
            dataset.Id,
            version.Id,
            version.VersionNumber,
            version.ContentRevision,
            AnalysisType.TextPreprocessing,
            configuration.Json,
            configuration.Hash,
            snapshots.Count,
            userId);

        var inputs = snapshots
            .Select((snapshot, index) => new AnalysisRunInputDocument(
                run.Id,
                snapshot.DocumentId,
                snapshot.TextHash,
                index + 1))
            .ToArray();

        await _runs.AddAsync(run, inputs, cancellationToken);

        return run.ToDto();
    }
}
