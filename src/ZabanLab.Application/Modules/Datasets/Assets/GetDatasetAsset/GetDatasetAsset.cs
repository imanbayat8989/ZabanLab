using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Assets.GetDatasetAsset;

public sealed record GetDatasetAssetQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid AssetId,
    bool IncludeDeleted = false) : IQuery<DatasetAssetDto>;

public sealed class GetDatasetAssetQueryValidator : AbstractValidator<GetDatasetAssetQuery>
{
    public GetDatasetAssetQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.AssetId)
            .NotEmpty().WithMessage("An asset identifier is required.");
    }
}

public sealed class GetDatasetAssetQueryHandler
    : IRequestHandler<GetDatasetAssetQuery, DatasetAssetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetAssetRepository _assets;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetAssetQueryHandler(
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

    public async Task<DatasetAssetDto> Handle(
        GetDatasetAssetQuery request,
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

        var asset = await _assets.GetByIdAsync(version.Id, request.AssetId, cancellationToken)
            ?? throw new NotFoundException("Dataset asset", request.AssetId);

        return asset.ToDto();
    }
}
