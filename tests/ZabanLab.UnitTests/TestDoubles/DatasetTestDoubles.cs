using System.Security.Cryptography;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.TestDoubles;

internal sealed class InMemoryDatasetRepository : IDatasetRepository
{
    public List<Dataset> Datasets { get; } = [];

    public Task<Dataset?> GetByIdAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Datasets.FirstOrDefault(dataset =>
            dataset.ProjectId == projectId && dataset.Id == datasetId && !dataset.IsDeleted));

    public Task<Dataset?> GetByIdIncludingDeletedAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Datasets.FirstOrDefault(dataset =>
            dataset.ProjectId == projectId && dataset.Id == datasetId));

    public Task<bool> NameExistsAsync(
        Guid projectId,
        string name,
        Guid? excludeDatasetId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Datasets.Any(dataset =>
            !dataset.IsDeleted &&
            dataset.ProjectId == projectId &&
            dataset.Id != excludeDatasetId &&
            string.Equals(dataset.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)));

    public Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListAsync(
        DatasetListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = Datasets.Where(dataset => dataset.ProjectId == filter.ProjectId);

        if (!filter.IncludeDeleted)
        {
            query = query.Where(dataset => !dataset.IsDeleted);
        }

        if (filter.Status is not null)
        {
            query = query.Where(dataset => dataset.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            query = query.Where(dataset =>
                dataset.Name.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                (dataset.Description?.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        IOrderedEnumerable<Dataset> ordered = filter.SortBy.ToLowerInvariant() switch
        {
            "name" => filter.Descending
                ? query.OrderByDescending(dataset => dataset.Name, StringComparer.OrdinalIgnoreCase)
                : query.OrderBy(dataset => dataset.Name, StringComparer.OrdinalIgnoreCase),
            "status" => filter.Descending
                ? query.OrderByDescending(dataset => dataset.Status)
                : query.OrderBy(dataset => dataset.Status),
            "updatedatutc" => filter.Descending
                ? query.OrderByDescending(dataset => dataset.UpdatedAtUtc)
                : query.OrderBy(dataset => dataset.UpdatedAtUtc),
            "latestversionnumber" => filter.Descending
                ? query.OrderByDescending(dataset => dataset.LatestVersionNumber)
                : query.OrderBy(dataset => dataset.LatestVersionNumber),
            _ => filter.Descending
                ? query.OrderByDescending(dataset => dataset.CreatedAtUtc)
                : query.OrderBy(dataset => dataset.CreatedAtUtc)
        };

        var items = ordered.ThenBy(dataset => dataset.Id).ToArray();
        var pageItems = items.Skip(filter.Skip).Take(filter.PageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<Dataset>)pageItems, items.Length));
    }

    public Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = Datasets
            .Where(dataset => dataset.IsDeleted)
            .OrderByDescending(dataset => dataset.DeletedAtUtc)
            .ThenBy(dataset => dataset.Id)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<Dataset>)pageItems, items.Length));
    }

    public Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default)
    {
        if (Datasets.All(existing => existing.Id != dataset.Id))
        {
            Datasets.Add(dataset);
        }

        return Task.CompletedTask;
    }

    public Task UpdateAsync(Dataset dataset, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class InMemoryDatasetVersionRepository : IDatasetVersionRepository
{
    private readonly InMemoryDatasetDocumentRepository _documents;
    private readonly InMemoryDatasetAssetRepository _assets;

    public InMemoryDatasetVersionRepository(
        InMemoryDatasetDocumentRepository documents,
        InMemoryDatasetAssetRepository assets)
    {
        _documents = documents;
        _assets = assets;
    }

    public List<DatasetVersion> Versions { get; } = [];

    public Task<DatasetVersion?> GetByNumberAsync(
        Guid datasetId,
        int versionNumber,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Versions.FirstOrDefault(version =>
            version.DatasetId == datasetId && version.VersionNumber == versionNumber));

    public Task<DatasetVersion?> GetDraftAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Versions.FirstOrDefault(version =>
            version.DatasetId == datasetId && version.Status == DatasetVersionStatus.Draft));

    public Task<DatasetVersion?> GetLatestPublishedAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Versions
            .Where(version => version.DatasetId == datasetId &&
                              version.Status == DatasetVersionStatus.Published)
            .OrderByDescending(version => version.VersionNumber)
            .FirstOrDefault());

    public Task<bool> HasDraftAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Versions.Any(version =>
            version.DatasetId == datasetId && version.Status == DatasetVersionStatus.Draft));

    public Task<(IReadOnlyList<DatasetVersion> Items, int TotalCount)> ListAsync(
        DatasetVersionListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = Versions
            .Where(version => version.DatasetId == filter.DatasetId &&
                              filter.VisibleStatuses.Contains(version.Status));

        if (filter.Status is not null)
        {
            query = query.Where(version => version.Status == filter.Status);
        }

        var items = query
            .OrderBy(version => version.VersionNumber)
            .ToArray();
        var pageItems = items.Skip(filter.Skip).Take(filter.PageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<DatasetVersion>)pageItems, items.Length));
    }

    public Task<DatasetVersionNumbers> GetVersionNumbersAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var draft = Versions
            .Where(version => version.DatasetId == datasetId &&
                              version.Status == DatasetVersionStatus.Draft)
            .OrderByDescending(version => version.VersionNumber)
            .FirstOrDefault();

        var published = Versions
            .Where(version => version.DatasetId == datasetId &&
                              version.Status == DatasetVersionStatus.Published)
            .OrderByDescending(version => version.VersionNumber)
            .FirstOrDefault();

        return Task.FromResult(new DatasetVersionNumbers(
            draft?.VersionNumber,
            published?.VersionNumber));
    }

    public Task<DatasetVersionStatistics> GetStatisticsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default)
    {
        var documents = _documents.Documents
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .ToArray();
        var assetCount = _assets.Assets.Count(asset => asset.DatasetVersionId == datasetVersionId);

        return Task.FromResult(new DatasetVersionStatistics(
            documents.Length,
            assetCount,
            documents.Sum(document => (long)document.CharacterCount)));
    }

    public Task AddAsync(DatasetVersion version, CancellationToken cancellationToken = default)
    {
        if (Versions.All(existing => existing.Id != version.Id))
        {
            Versions.Add(version);
        }

        return Task.CompletedTask;
    }

    public Task UpdateAsync(DatasetVersion version, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class InMemoryDatasetDocumentRepository : IDatasetDocumentRepository
{
    public List<DatasetDocument> Documents { get; } = [];

    public Task<DatasetDocument?> GetByIdAsync(
        Guid datasetVersionId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Documents.FirstOrDefault(document =>
            document.DatasetVersionId == datasetVersionId && document.Id == documentId));

    public Task<IReadOnlyList<DatasetDocument>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatasetDocument>>(Documents
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .ToArray());

    public Task<IReadOnlyList<DatasetDocumentSnapshot>> ListSnapshotsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatasetDocumentSnapshot>>(Documents
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .Select(document => new DatasetDocumentSnapshot(document.Id, document.TextHash))
            .ToArray());

    public Task<(IReadOnlyList<DatasetDocument> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var query = Documents.Where(document => document.DatasetVersionId == datasetVersionId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(document =>
                (document.ExternalId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (document.Title?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                document.Text.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        var items = query
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<DatasetDocument>)pageItems, items.Length));
    }

    public Task<bool> ExternalIdExistsAsync(
        Guid datasetVersionId,
        string externalId,
        Guid? excludeDocumentId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Documents.Any(document =>
            document.DatasetVersionId == datasetVersionId &&
            document.Id != excludeDocumentId &&
            string.Equals(document.ExternalId, externalId.Trim(), StringComparison.Ordinal)));

    public Task AddRangeAsync(
        IReadOnlyList<DatasetDocument> documents,
        CancellationToken cancellationToken = default)
    {
        foreach (var document in documents)
        {
            if (Documents.All(existing => existing.Id != document.Id))
            {
                Documents.Add(document);
            }
        }

        return Task.CompletedTask;
    }

    public Task UpdateAsync(DatasetDocument document, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task RemoveAsync(DatasetDocument document, CancellationToken cancellationToken = default)
    {
        Documents.RemoveAll(existing => existing.Id == document.Id);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryDatasetAssetRepository : IDatasetAssetRepository
{
    public List<DatasetAsset> Assets { get; } = [];

    public Task<DatasetAsset?> GetByIdAsync(
        Guid datasetVersionId,
        Guid assetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Assets.FirstOrDefault(asset =>
            asset.DatasetVersionId == datasetVersionId && asset.Id == assetId));

    public Task<int?> GetVersionNumberAsync(
        Guid datasetId,
        Guid assetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<int?>(null);

    public Task<IReadOnlyList<DatasetAsset>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatasetAsset>>(Assets
            .Where(asset => asset.DatasetVersionId == datasetVersionId)
            .OrderBy(asset => asset.CreatedAtUtc)
            .ThenBy(asset => asset.Id)
            .ToArray());

    public Task<(IReadOnlyList<DatasetAsset> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = Assets
            .Where(asset => asset.DatasetVersionId == datasetVersionId)
            .OrderBy(asset => asset.CreatedAtUtc)
            .ThenBy(asset => asset.Id)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<DatasetAsset>)pageItems, items.Length));
    }

    public Task AddAsync(DatasetAsset asset, CancellationToken cancellationToken = default)
    {
        if (Assets.All(existing => existing.Id != asset.Id))
        {
            Assets.Add(asset);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(DatasetAsset asset, CancellationToken cancellationToken = default)
    {
        Assets.RemoveAll(existing => existing.Id == asset.Id);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryDatasetValidationRepository : IDatasetValidationRepository
{
    public List<DatasetValidationRun> Runs { get; } = [];

    public Dictionary<Guid, List<DatasetValidationIssue>> Issues { get; } = [];

    public Task<int> GetNextRunNumberAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Runs
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .Select(run => run.RunNumber)
            .DefaultIfEmpty(0)
            .Max() + 1);

    public Task AddAsync(
        DatasetValidationRun run,
        IReadOnlyList<DatasetValidationIssue> issues,
        CancellationToken cancellationToken = default)
    {
        Runs.Add(run);
        Issues[run.Id] = issues.ToList();
        return Task.CompletedTask;
    }

    public Task<DatasetValidationRun?> GetAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Runs.FirstOrDefault(run =>
            run.DatasetVersionId == datasetVersionId && run.Id == runId));

    public Task<DatasetValidationRun?> GetLatestAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Runs
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .OrderByDescending(run => run.RunNumber)
            .FirstOrDefault());

    public Task<IReadOnlyList<DatasetValidationIssue>> ListIssuesAsync(
        Guid validationRunId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatasetValidationIssue>>(
            Issues.TryGetValue(validationRunId, out var issues) ? issues.ToArray() : []);

    public Task<(IReadOnlyList<DatasetValidationRun> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = Runs
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .OrderByDescending(run => run.RunNumber)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<DatasetValidationRun>)pageItems, items.Length));
    }
}

internal sealed class InMemoryDatasetActivityRepository : IDatasetActivityRepository
{
    public List<DatasetActivity> Activities { get; } = [];

    public Task AddAsync(DatasetActivity activity, CancellationToken cancellationToken = default)
    {
        Activities.Add(activity);
        return Task.CompletedTask;
    }

    public Task<(IReadOnlyList<DatasetActivity> Items, int TotalCount)> ListAsync(
        Guid datasetId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = Activities
            .Where(activity => activity.DatasetId == datasetId)
            .OrderByDescending(activity => activity.CreatedAtUtc)
            .ThenByDescending(activity => activity.Id)
            .ToArray();
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        return Task.FromResult(((IReadOnlyList<DatasetActivity>)pageItems, items.Length));
    }
}

internal sealed class TrackingProjectWorkflowExecutor : IProjectWorkflowExecutor
{
    public int ProjectLockCalls { get; private set; }

    public int TransactionCalls { get; private set; }

    public Action? BeforeProjectLock { get; set; }

    public Task<T> ExecuteWithProjectLockAsync<T>(
        Guid projectId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ProjectLockCalls++;
        BeforeProjectLock?.Invoke();
        return operation(cancellationToken);
    }

    public Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        TransactionCalls++;
        return operation(cancellationToken);
    }
}

internal sealed class FakeFileStorage : IFileStorage
{
    public string ProviderName => "local";

    public Dictionary<string, byte[]> Files { get; } = [];

    public Dictionary<string, FileStorageInfo?> InfoOverrides { get; } = [];

    public List<string> DeletedKeys { get; } = [];

    public Exception? SaveException { get; set; }

    public Exception? DeleteException { get; set; }

    public async Task<StoredFile> SaveAsync(
        Stream content,
        FileStorageWriteOptions options,
        CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            throw SaveException;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        long total = 0;
        int read;

        while ((read = await content.ReadAsync(chunk.AsMemory(), cancellationToken)) > 0)
        {
            total += read;

            if (total > options.MaxBytes)
            {
                throw new InvalidOperationException("The file exceeds the configured maximum size.");
            }

            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        var now = DateTimeOffset.UtcNow;
        var key = $"assets/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{options.Extension}";
        Files[key] = bytes;
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        return new StoredFile(key, ProviderName, bytes.LongLength, hash);
    }

    public Task<FileStorageInfo?> GetInfoAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        if (InfoOverrides.TryGetValue(storageKey, out var overrideInfo))
        {
            return Task.FromResult(overrideInfo);
        }

        return Task.FromResult(Files.TryGetValue(storageKey, out var bytes)
            ? new FileStorageInfo(bytes.LongLength, "application/octet-stream", null)
            : null);
    }

    public Task<FileStorageContent?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        if (!Files.TryGetValue(storageKey, out var bytes))
        {
            return Task.FromResult<FileStorageContent?>(null);
        }

        return Task.FromResult<FileStorageContent?>(
            new FileStorageContent(new MemoryStream(bytes, writable: false), "application/octet-stream", bytes.LongLength));
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        DeletedKeys.Add(storageKey);

        if (DeleteException is not null)
        {
            throw DeleteException;
        }

        Files.Remove(storageKey);
        return Task.CompletedTask;
    }
}

internal sealed class DatasetTestContext
{
    public Guid OwnerId { get; } = Guid.CreateVersion7();
    public Guid CollaboratorId { get; } = Guid.CreateVersion7();
    public Guid ReviewerMemberId { get; } = Guid.CreateVersion7();
    public Guid ViewerId { get; } = Guid.CreateVersion7();
    public Guid AdminId { get; } = Guid.CreateVersion7();
    public Guid OutsiderId { get; } = Guid.CreateVersion7();

    public InMemoryResearchProjectRepository Projects { get; } = new();
    public InMemoryProjectMemberRepository Members { get; } = new();
    public InMemoryDatasetRepository Datasets { get; } = new();
    public InMemoryDatasetDocumentRepository Documents { get; } = new();
    public InMemoryDatasetAssetRepository Assets { get; } = new();
    public InMemoryDatasetVersionRepository Versions { get; }
    public InMemoryDatasetValidationRepository ValidationRuns { get; } = new();
    public InMemoryDatasetActivityRepository Activities { get; } = new();
    public FakeFileStorage Storage { get; } = new();
    public TrackingProjectWorkflowExecutor Workflow { get; } = new();
    public DatasetAssetUploadOptions UploadOptions { get; } = DatasetAssetUploadOptions.Default;
    public FixedClock Clock { get; } = FixedClock.Default;

    public ResearchProject Project { get; }
    public Dataset Dataset { get; private set; } = null!;
    public DatasetVersion Version { get; private set; } = null!;

    public DatasetTestContext(
        DatasetStatus datasetStatus = DatasetStatus.Draft,
        ProjectStatus projectStatus = ProjectStatus.Active,
        DatasetVersionStatus versionStatus = DatasetVersionStatus.Draft,
        bool seedDataset = true,
        bool seedVersion = true)
    {
        Versions = new InMemoryDatasetVersionRepository(Documents, Assets);
        Project = ResearchProject.Create("Dataset project", "Research project", OwnerId);
        ApplyProjectStatus(Project, projectStatus);
        Projects.AddAsync(Project).GetAwaiter().GetResult();

        Members.AddAsync(ProjectMember.Create(Project.Id, OwnerId, ProjectRole.Owner))
            .GetAwaiter().GetResult();
        Members.AddAsync(ProjectMember.Create(Project.Id, CollaboratorId, ProjectRole.Collaborator))
            .GetAwaiter().GetResult();
        Members.AddAsync(ProjectMember.Create(Project.Id, ReviewerMemberId, ProjectRole.Reviewer))
            .GetAwaiter().GetResult();
        Members.AddAsync(ProjectMember.Create(Project.Id, ViewerId, ProjectRole.Viewer))
            .GetAwaiter().GetResult();

        if (!seedDataset)
        {
            return;
        }

        Dataset = Dataset.Create(Project.Id, "Persian Corpus", "Curated Persian text", "fa");
        Datasets.AddAsync(Dataset).GetAwaiter().GetResult();

        if (!seedVersion)
        {
            return;
        }

        var versionNumber = Dataset.AllocateNextVersionNumber();
        Version = DatasetVersion.CreateDraft(
            Dataset.Id,
            versionNumber,
            "Initial release",
            "Public posts for research",
            "CC-BY-4.0",
            "https://example.org/source",
            "Example Research Group (2026)");

        if (versionStatus == DatasetVersionStatus.Published)
        {
            Version.MarkPublished(Clock.UtcNow, OwnerId);
        }
        else if (versionStatus == DatasetVersionStatus.Discarded)
        {
            Version.MarkDiscarded(Clock.UtcNow);
        }

        ApplyDatasetStatus(Dataset, datasetStatus);
        Versions.AddAsync(Version).GetAwaiter().GetResult();
    }

    public FakeCurrentUser Owner => User(OwnerId, RoleNames.Researcher);
    public FakeCurrentUser Collaborator => User(CollaboratorId, RoleNames.Researcher);
    public FakeCurrentUser ReviewerMember => User(ReviewerMemberId, RoleNames.Reviewer);
    public FakeCurrentUser Viewer => User(ViewerId);
    public FakeCurrentUser Admin => User(AdminId, RoleNames.Administrator);
    public FakeCurrentUser OutsiderReviewer => User(OutsiderId, RoleNames.Reviewer);
    public FakeCurrentUser OutsiderResearcher => User(OutsiderId, RoleNames.Researcher);

    public static FakeCurrentUser User(Guid? id, params string[] roles) =>
        new()
        {
            UserId = id,
            Roles = new HashSet<string>(roles, StringComparer.Ordinal)
        };

    public void SeedDocument(string externalId, string text, string? title = null)
    {
        var document = DatasetDocument.Create(Version.Id, text, externalId, title);
        Documents.AddRangeAsync([document]).GetAwaiter().GetResult();
    }

    public DatasetAsset SeedAsset(
        DatasetAssetType assetType = DatasetAssetType.CorpusFile,
        string fileName = "data.csv",
        string content = "a,b\n1,2\n")
    {
        var key = $"assets/2026/12/{Guid.NewGuid():N}.csv";
        Storage.Files[key] = System.Text.Encoding.UTF8.GetBytes(content);
        var hash = Convert.ToHexString(SHA256.HashData(Storage.Files[key])).ToLowerInvariant();
        var asset = DatasetAsset.Create(
            Version.Id,
            assetType,
            fileName,
            "text/csv; charset=utf-8",
            Storage.Files[key].LongLength,
            hash,
            "local",
            key);
        Assets.AddAsync(asset).GetAwaiter().GetResult();
        return asset;
    }

    private static void ApplyProjectStatus(ResearchProject project, ProjectStatus status)
    {
        switch (status)
        {
            case ProjectStatus.Draft:
                break;
            case ProjectStatus.Active:
                project.Activate();
                break;
            case ProjectStatus.UnderReview:
                project.Activate();
                project.SubmitForReview();
                break;
            case ProjectStatus.ChangesRequested:
                project.Activate();
                project.SubmitForReview();
                project.RequestChanges();
                break;
            case ProjectStatus.Approved:
                project.Activate();
                project.SubmitForReview();
                project.ApproveReview();
                break;
            case ProjectStatus.Archived:
                project.Archive();
                break;
        }
    }

    private static void ApplyDatasetStatus(Dataset dataset, DatasetStatus status)
    {
        switch (status)
        {
            case DatasetStatus.Draft:
                break;
            case DatasetStatus.Active:
                dataset.MarkActive();
                break;
            case DatasetStatus.Deprecated:
                dataset.MarkActive();
                dataset.Deprecate();
                break;
            case DatasetStatus.Archived:
                dataset.Archive();
                break;
        }
    }
}
