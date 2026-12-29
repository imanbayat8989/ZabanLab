using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisResults;

public sealed record ListAnalysisResultsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid RunId,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<AnalysisDocumentResultDto>>;

public sealed class ListAnalysisResultsQueryValidator : AbstractValidator<ListAnalysisResultsQuery>
{
    public ListAnalysisResultsQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.RunId)
            .NotEmpty().WithMessage("An analysis run identifier is required.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}

public sealed class ListAnalysisResultsQueryHandler
    : IRequestHandler<ListAnalysisResultsQuery, PagedResult<AnalysisDocumentResultDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IAnalysisRunRepository _runs;
    private readonly IAnalysisDocumentResultRepository _results;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListAnalysisResultsQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IAnalysisRunRepository runs,
        IAnalysisDocumentResultRepository results,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _runs = runs;
        _results = results;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<AnalysisDocumentResultDto>> Handle(
        ListAnalysisResultsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            includeDeleted: false,
            DatasetOperation.ViewAnalysis,
            "You are not allowed to read analysis results of this dataset version.",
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

        _ = await _runs.GetByIdAsync(version.Id, request.RunId, cancellationToken)
            ?? throw new NotFoundException("Analysis run", request.RunId);

        var (items, totalCount) = await _results.ListAsync(
            request.RunId,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<AnalysisDocumentResultDto>(
            items.Select(result => result.ToDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
