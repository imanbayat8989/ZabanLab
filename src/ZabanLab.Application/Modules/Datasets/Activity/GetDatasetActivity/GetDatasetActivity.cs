using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Activity.GetDatasetActivity;

public sealed record GetDatasetActivityQuery(
    Guid ProjectId,
    Guid DatasetId,
    int Page = 1,
    int PageSize = 20,
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetActivityDto>>;

public sealed class GetDatasetActivityQueryValidator : AbstractValidator<GetDatasetActivityQuery>
{
    public GetDatasetActivityQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}

public sealed class GetDatasetActivityQueryHandler
    : IRequestHandler<GetDatasetActivityQuery, PagedResult<DatasetActivityDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetActivityQueryHandler(
        IDatasetRepository datasets,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _activity = activity;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DatasetActivityDto>> Handle(
        GetDatasetActivityQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewActivity,
            "You are not allowed to read the activity of this dataset.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var (items, totalCount) = await _activity.ListAsync(
            dataset.Id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<DatasetActivityDto>(
            items.Select(activity => activity.ToDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
