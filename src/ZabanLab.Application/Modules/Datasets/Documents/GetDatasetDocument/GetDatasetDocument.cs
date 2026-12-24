using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Documents.GetDatasetDocument;

public sealed record GetDatasetDocumentQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid DocumentId,
    bool IncludeDeleted = false) : IQuery<DatasetDocumentDto>;

public sealed class GetDatasetDocumentQueryValidator : AbstractValidator<GetDatasetDocumentQuery>
{
    public GetDatasetDocumentQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.DocumentId)
            .NotEmpty().WithMessage("A document identifier is required.");
    }
}

public sealed class GetDatasetDocumentQueryHandler
    : IRequestHandler<GetDatasetDocumentQuery, DatasetDocumentDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetDocumentRepository _documents;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetDocumentQueryHandler(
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

    public async Task<DatasetDocumentDto> Handle(
        GetDatasetDocumentQuery request,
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

        var document = await _documents.GetByIdAsync(version.Id, request.DocumentId, cancellationToken)
            ?? throw new NotFoundException("Dataset document", request.DocumentId);

        return document.ToDto();
    }
}
