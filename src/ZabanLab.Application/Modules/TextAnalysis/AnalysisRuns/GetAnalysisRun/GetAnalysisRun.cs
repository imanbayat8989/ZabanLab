using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.GetAnalysisRun;

public sealed record GetAnalysisRunQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid RunId) : IQuery<AnalysisRunDto>;

public sealed class GetAnalysisRunQueryValidator : AbstractValidator<GetAnalysisRunQuery>
{
    public GetAnalysisRunQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.RunId)
            .NotEmpty().WithMessage("An analysis run identifier is required.");
    }
}

public sealed class GetAnalysisRunQueryHandler
    : IRequestHandler<GetAnalysisRunQuery, AnalysisRunDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IAnalysisRunRepository _runs;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetAnalysisRunQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IAnalysisRunRepository runs,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _runs = runs;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<AnalysisRunDto> Handle(
        GetAnalysisRunQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            includeDeleted: false,
            DatasetOperation.ViewAnalysis,
            "You are not allowed to read analysis runs of this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions,
            dataset.Id,
            request.VersionNumber,
            cancellationToken);

        if (version.Status != DatasetVersionStatus.Published)
        {
            throw new NotFoundException("A published dataset version", request.VersionNumber);
        }

        var run = await _runs.GetByIdAsync(version.Id, request.RunId, cancellationToken)
            ?? throw new NotFoundException("Analysis run", request.RunId);

        return run.ToDto();
    }
}
