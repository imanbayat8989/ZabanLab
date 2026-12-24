using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.GetDatasetVersion;

public sealed record GetDatasetVersionQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    bool IncludeDeleted = false) : IQuery<DatasetVersionDto>;

public sealed class GetDatasetVersionQueryValidator : AbstractValidator<GetDatasetVersionQuery>
{
    public GetDatasetVersionQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");
    }
}

public sealed class GetDatasetVersionQueryHandler
    : IRequestHandler<GetDatasetVersionQuery, DatasetVersionDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetVersionQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<DatasetVersionDto> Handle(
        GetDatasetVersionQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions, dataset.Id, request.VersionNumber, cancellationToken);
        DatasetAuthorization.EnsureVersionVisible(version, caller);

        var statistics = await _versions.GetStatisticsAsync(version.Id, cancellationToken);
        return version.ToDto(statistics);
    }
}
