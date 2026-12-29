using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Datasets;

internal sealed record DatasetCaller(
    Guid UserId,
    bool IsAdministrator,
    ProjectRole? Role);

/// <summary>
/// Shared dataset authorization and state helpers. Dataset access never uses the
/// Phase 3 project View permission fallback for global Reviewers.
/// </summary>
internal static class DatasetAuthorization
{
    public static Guid RequireAuthenticatedUser(ICurrentUser currentUser) =>
        ProjectAuthorization.RequireAuthenticatedUser(currentUser);

    public static bool IsAdministrator(ICurrentUser currentUser) =>
        ProjectAuthorization.IsAdministrator(currentUser);

    public static async Task<DatasetCaller> ResolveCallerAsync(
        ResearchProject project,
        IProjectMemberRepository members,
        ICurrentUser currentUser,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (IsAdministrator(currentUser))
        {
            return new DatasetCaller(
                userId,
                true,
                ProjectAuthorization.ResolveRole(project, userId, null));
        }

        var membership = await ProjectAuthorization.FindMembershipAsync(
            members, project.Id, userId, cancellationToken);
        var role = ProjectAuthorization.ResolveRole(project, userId, membership);

        return new DatasetCaller(userId, false, role);
    }

    public static void Require(DatasetCaller caller, DatasetOperation operation, string message)
    {
        if (!DatasetAccessRules.HasPermission(caller.Role, caller.IsAdministrator, operation))
        {
            throw new ForbiddenException(message);
        }
    }

    public static async Task<(ResearchProject Project, DatasetCaller Caller)> LoadProjectAsync(
        Guid projectId,
        bool includeDeleted,
        DatasetOperation operation,
        string forbiddenMessage,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var isAdministrator = IsAdministrator(currentUser);

        if (includeDeleted && !isAdministrator)
        {
            throw new ForbiddenException("Only an administrator can read deleted dataset data.");
        }

        var project = includeDeleted && isAdministrator
            ? await projects.GetByIdIncludingDeletedAsync(projectId, cancellationToken)
            : await projects.GetByIdAsync(projectId, cancellationToken);

        if (project is null)
        {
            throw new NotFoundException("Research project", projectId);
        }

        var caller = await ResolveCallerAsync(project, members, currentUser, userId, cancellationToken);
        Require(caller, operation, forbiddenMessage);

        return (project, caller);
    }

    public static async Task<(ResearchProject Project, Dataset Dataset, DatasetCaller Caller)> LoadDatasetAsync(
        Guid projectId,
        Guid datasetId,
        bool includeDeleted,
        DatasetOperation operation,
        string forbiddenMessage,
        IResearchProjectRepository projects,
        IDatasetRepository datasets,
        IProjectMemberRepository members,
        ICurrentUser currentUser,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var (project, caller) = await LoadProjectAsync(
            projectId,
            includeDeleted,
            operation,
            forbiddenMessage,
            projects,
            members,
            currentUser,
            userId,
            cancellationToken);

        var dataset = includeDeleted && caller.IsAdministrator
            ? await datasets.GetByIdIncludingDeletedAsync(projectId, datasetId, cancellationToken)
            : await datasets.GetByIdAsync(projectId, datasetId, cancellationToken);

        if (dataset is null)
        {
            throw new NotFoundException("Dataset", datasetId);
        }

        return (project, dataset, caller);
    }

    public static void EnsureProjectWritable(ResearchProject project)
    {
        if (!DatasetAccessRules.CanWriteInProjectStatus(project.Status))
        {
            throw new ConflictException(
                $"Dataset changes are not allowed while the project is in status {project.Status}.");
        }
    }

    public static void EnsureProjectAllowsAnalysis(ResearchProject project)
    {
        if (project.IsDeleted)
        {
            throw new NotFoundException("Research project", project.Id);
        }

        if (!DatasetAccessRules.CanCreateAnalysisInProjectStatus(project.Status))
        {
            throw new ConflictException(
                $"Analysis runs cannot be created while the project is in status {project.Status}.");
        }
    }

    public static void EnsureDatasetContentWritable(Dataset dataset)
    {
        if (dataset.IsDeleted)
        {
            throw new NotFoundException("Dataset", dataset.Id);
        }

        if (dataset.Status is not (DatasetStatus.Draft or DatasetStatus.Active))
        {
            throw new ConflictException(
                $"Dataset content cannot be changed while the dataset is {dataset.Status}.");
        }
    }

    public static void EnsureVersionDraft(DatasetVersion version)
    {
        if (version.Status != DatasetVersionStatus.Draft)
        {
            throw new ConflictException(
                $"Only a draft version can be changed. This version is {version.Status}.");
        }
    }

    public static void EnsureVersionVisible(DatasetVersion version, DatasetCaller caller)
    {
        if (!DatasetAccessRules.CanReadVersion(
                version.Status, caller.Role, caller.IsAdministrator))
        {
            throw new ForbiddenException("You are not allowed to read this dataset version.");
        }
    }

    public static IReadOnlySet<DatasetVersionStatus> GetVisibleVersionStatuses(DatasetCaller caller)
    {
        return Enum.GetValues<DatasetVersionStatus>()
            .Where(status => DatasetAccessRules.CanReadVersion(
                status, caller.Role, caller.IsAdministrator))
            .ToHashSet();
    }

    public static async Task<DatasetVersion> RequireVersionAsync(
        IDatasetVersionRepository versions,
        Guid datasetId,
        int versionNumber,
        CancellationToken cancellationToken)
    {
        return await versions.GetByNumberAsync(datasetId, versionNumber, cancellationToken)
            ?? throw new NotFoundException("Dataset version", versionNumber);
    }
}
