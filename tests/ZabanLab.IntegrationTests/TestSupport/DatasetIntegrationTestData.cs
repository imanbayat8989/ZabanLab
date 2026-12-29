using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.IntegrationTests.TestSupport;

internal static class DatasetIntegrationTestData
{
    public static async Task<Guid> CreateUserAsync(IServiceScope scope, string prefix)
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
        var email = $"{prefix}.{Guid.NewGuid():N}@example.org";
        var user = new ApplicationUser
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant()
        };

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();
        return user.Id;
    }

    public static async Task<ResearchProject> CreateProjectAsync(
        IServiceScope scope,
        Guid ownerId,
        bool activate = true)
    {
        var projects = scope.ServiceProvider.GetRequiredService<IResearchProjectRepository>();
        var project = ResearchProject.Create(
            $"Project {Guid.NewGuid():N}",
            "Dataset integration test project",
            ownerId);

        if (activate)
        {
            project.Activate();
        }

        await projects.AddAsync(project);
        return project;
    }

    public static async Task<(Dataset Dataset, DatasetVersion Version)> CreateDatasetAsync(
        IServiceScope scope,
        Guid projectId,
        string? name = null,
        string? versionDescription = null)
    {
        var datasets = scope.ServiceProvider.GetRequiredService<IDatasetRepository>();
        var versions = scope.ServiceProvider.GetRequiredService<IDatasetVersionRepository>();
        var dataset = Dataset.Create(
            projectId,
            name ?? $"Dataset {Guid.NewGuid():N}",
            "Dataset integration test data",
            "fa");
        var versionNumber = dataset.AllocateNextVersionNumber();
        var version = DatasetVersion.CreateDraft(
            dataset.Id,
            versionNumber,
            versionDescription ?? "Initial release",
            "Public posts for research",
            "CC-BY-4.0",
            "https://example.org/source",
            "Example Research Group (2026)");

        await datasets.AddAsync(dataset);
        await versions.AddAsync(version);
        return (dataset, version);
    }

    public static string NewStorageKey(string extension = ".csv") =>
        $"assets/2026/12/{Guid.NewGuid():N}{extension}";

    public static DatasetAsset CreateAsset(
        Guid datasetVersionId,
        string? storageKey = null,
        string sha256Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        long sizeBytes = 10)
    {
        return DatasetAsset.Create(
            datasetVersionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            "text/csv; charset=utf-8",
            sizeBytes,
            sha256Hash,
            "local",
            storageKey ?? NewStorageKey());
    }
}
