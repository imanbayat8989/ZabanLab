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

namespace ZabanLab.Application.Modules.TextAnalysis.AnalysisRuns.ListAnalysisRuns;

public sealed record ListAnalysisRunsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<AnalysisRunSummaryDto>>;

public sealed class ListAnalysisRunsQueryValidator : AbstractValidator<ListAnalysisRunsQuery>
{
    public ListAnalysisRunsQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}

public sealed class ListAnalysisRunsQueryHandler
    : IRequestHandler<ListAnalysisRunsQuery, PagedResult<AnalysisRunSummaryDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IAnalysisRunRepository _runs;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListAnalysisRunsQueryHandler(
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

    public async Task<PagedResult<AnalysisRunSummaryDto>> Handle(
        ListAnalysisRunsQuery request,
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

        var (items, totalCount) = await _runs.ListByVersionAsync(
            version.Id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<AnalysisRunSummaryDto>(
            items,
            request.Page,
            request.PageSize,
            totalCount);
    }
}
