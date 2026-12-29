using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.GetDataset;

public sealed record GetDatasetQuery(
    Guid ProjectId,
    Guid DatasetId,
    bool IncludeDeleted = false) : IQuery<DatasetDto>;

public sealed class GetDatasetQueryValidator : AbstractValidator<GetDatasetQuery>
{
    public GetDatasetQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");
    }
}

public sealed class GetDatasetQueryHandler : IRequestHandler<GetDatasetQuery, DatasetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetQueryHandler(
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

    public async Task<DatasetDto> Handle(GetDatasetQuery request, CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read this dataset.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var numbers = await _versions.GetVersionNumbersAsync(dataset.Id, cancellationToken);

        return dataset.ToDto(numbers.DraftVersionNumber, numbers.LatestPublishedVersionNumber);
    }
}
