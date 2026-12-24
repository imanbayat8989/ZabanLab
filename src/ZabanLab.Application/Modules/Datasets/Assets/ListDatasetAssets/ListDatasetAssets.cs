using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Assets.ListDatasetAssets;

public sealed record ListDatasetAssetsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    int Page = 1,
    int PageSize = 20,
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetAssetDto>>;

public sealed class ListDatasetAssetsQueryValidator : AbstractValidator<ListDatasetAssetsQuery>
{
    public ListDatasetAssetsQueryValidator()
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

public sealed class ListDatasetAssetsQueryHandler
    : IRequestHandler<ListDatasetAssetsQuery, PagedResult<DatasetAssetDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetAssetRepository _assets;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListDatasetAssetsQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetAssetRepository assets,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _assets = assets;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DatasetAssetDto>> Handle(
        ListDatasetAssetsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read assets in this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions, dataset.Id, request.VersionNumber, cancellationToken);
        DatasetAuthorization.EnsureVersionVisible(version, caller);

        var (items, totalCount) = await _assets.ListAsync(
            version.Id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<DatasetAssetDto>(
            items.Select(asset => asset.ToDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
