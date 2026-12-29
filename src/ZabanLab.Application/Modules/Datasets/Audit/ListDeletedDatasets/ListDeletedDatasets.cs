using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Audit.ListDeletedDatasets;

public sealed record ListDeletedDatasetsQuery(
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<DeletedDatasetDto>>;

public sealed class ListDeletedDatasetsQueryValidator : AbstractValidator<ListDeletedDatasetsQuery>
{
    public ListDeletedDatasetsQueryValidator()
    {
        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}

public sealed class ListDeletedDatasetsQueryHandler
    : IRequestHandler<ListDeletedDatasetsQuery, PagedResult<DeletedDatasetDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly ICurrentUser _currentUser;

    public ListDeletedDatasetsQueryHandler(
        IDatasetRepository datasets,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DeletedDatasetDto>> Handle(
        ListDeletedDatasetsQuery request,
        CancellationToken cancellationToken)
    {
        DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        if (!DatasetAuthorization.IsAdministrator(_currentUser))
        {
            throw new ForbiddenException("Only an administrator can list deleted datasets.");
        }

        var (items, totalCount) = await _datasets.ListDeletedAsync(
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<DeletedDatasetDto>(
            items.Select(dataset => dataset.ToDeletedDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
