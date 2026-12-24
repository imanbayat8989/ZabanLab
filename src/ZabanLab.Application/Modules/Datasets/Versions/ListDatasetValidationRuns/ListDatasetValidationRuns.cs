using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Versions.ListDatasetValidationRuns;

public sealed record ListDatasetValidationRunsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    int Page = 1,
    int PageSize = 20,
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetValidationRunSummaryDto>>;

public sealed class ListDatasetValidationRunsQueryValidator
    : AbstractValidator<ListDatasetValidationRunsQuery>
{
    public ListDatasetValidationRunsQueryValidator()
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

public sealed class ListDatasetValidationRunsQueryHandler
    : IRequestHandler<ListDatasetValidationRunsQuery, PagedResult<DatasetValidationRunSummaryDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetValidationRepository _validation;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListDatasetValidationRunsQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetValidationRepository validation,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _validation = validation;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DatasetValidationRunSummaryDto>> Handle(
        ListDatasetValidationRunsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read validation reports for this dataset.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions, dataset.Id, request.VersionNumber, cancellationToken);
        DatasetAuthorization.EnsureVersionVisible(version, caller);

        var (items, totalCount) = await _validation.ListAsync(
            version.Id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<DatasetValidationRunSummaryDto>(
            items.Select(run => run.ToSummaryDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
