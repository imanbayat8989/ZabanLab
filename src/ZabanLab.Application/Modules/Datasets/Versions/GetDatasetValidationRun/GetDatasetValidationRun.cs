using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.GetDatasetValidationRun;

public sealed record GetDatasetValidationRunQuery(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid RunId,
    bool IncludeDeleted = false) : IQuery<DatasetValidationRunDto>;

public sealed class GetDatasetValidationRunQueryValidator : AbstractValidator<GetDatasetValidationRunQuery>
{
    public GetDatasetValidationRunQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(query => query.RunId)
            .NotEmpty().WithMessage("A validation run identifier is required.");
    }
}

public sealed class GetDatasetValidationRunQueryHandler
    : IRequestHandler<GetDatasetValidationRunQuery, DatasetValidationRunDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetValidationRepository _validation;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetDatasetValidationRunQueryHandler(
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

    public async Task<DatasetValidationRunDto> Handle(
        GetDatasetValidationRunQuery request,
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

        var run = await _validation.GetAsync(version.Id, request.RunId, cancellationToken)
            ?? throw new NotFoundException("Dataset validation run", request.RunId);

        var issues = await _validation.ListIssuesAsync(run.Id, cancellationToken);
        return run.ToDto(issues);
    }
}
