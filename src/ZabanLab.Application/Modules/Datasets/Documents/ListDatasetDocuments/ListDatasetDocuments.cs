using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Documents.ListDatasetDocuments;

public sealed record ListDatasetDocumentsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    int Page = 1,
    int PageSize = 20,
    string? Search = null,
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetDocumentSummaryDto>>;

public sealed class ListDatasetDocumentsQueryValidator : AbstractValidator<ListDatasetDocumentsQuery>
{
    public ListDatasetDocumentsQueryValidator()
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

        RuleFor(query => query.Search)
            .MaximumLength(200);
    }
}

public sealed class ListDatasetDocumentsQueryHandler
    : IRequestHandler<ListDatasetDocumentsQuery, PagedResult<DatasetDocumentSummaryDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListDatasetDocumentsQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetDocumentRepository documents,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _documents = documents;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DatasetDocumentSummaryDto>> Handle(
        ListDatasetDocumentsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read documents in this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var version = await DatasetAuthorization.RequireVersionAsync(
            _versions, dataset.Id, request.VersionNumber, cancellationToken);
        DatasetAuthorization.EnsureVersionVisible(version, caller);

        var (items, totalCount) = await _documents.ListAsync(
            version.Id,
            request.Page,
            request.PageSize,
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            cancellationToken);

        return new PagedResult<DatasetDocumentSummaryDto>(
            items.Select(document => document.ToSummaryDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
