using System.Net;
using System.Text.Json;
using Xunit.Sdk;

namespace ZabanLab.IntegrationTests.TestSupport;

internal sealed record PublishedAnalysisDataset(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid VersionId,
    Guid[] DocumentIds,
    string[] Texts);

internal static class AnalysisApiTestSupport
{
    public static string RunsPath(Guid projectId, Guid datasetId, int versionNumber) =>
        $"/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs";

    public static async Task<PublishedAnalysisDataset> CreatePublishedDatasetAsync(
        DatasetApiUser owner,
        params string[] texts)
    {
        var projectId = await DatasetApiTestSupport.CreateProjectAsync(
            owner.Client,
            DatasetApiTestSupport.UniqueName("Analysis project"));
        var datasetPayload = await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            DatasetApiTestSupport.UniqueName("Analysis dataset"));
        var datasetId = datasetPayload.GetProperty("id").GetGuid();

        var result = await AddDocumentsAndPublishAsync(owner, projectId, datasetId, texts);

        return new PublishedAnalysisDataset(
            projectId,
            datasetId,
            1,
            result.VersionId,
            result.DocumentIds,
            result.Texts);
    }

    public static async Task<(Guid DatasetId, Guid[] DocumentIds, string[] Texts)> CreateDraftDatasetAsync(
        DatasetApiUser owner,
        Guid projectId,
        params string[] texts)
    {
        var datasetPayload = await DatasetApiTestSupport.CreateDatasetAsync(
            owner.Client,
            projectId,
            DatasetApiTestSupport.UniqueName("Analysis draft dataset"));
        var datasetId = datasetPayload.GetProperty("id").GetGuid();
        var documentTexts = texts.Length == 0 ? new[] { "این یک متن پیش‌نویس است." } : texts;

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var addResponse = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            BuildDocumentPayloads(documentTexts));
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);
        var added = await addResponse.ReadJsonAsync();
        var documentIds = added.GetProperty("documentIds").EnumerateArray()
            .Select(item => item.GetGuid())
            .ToArray();

        return (datasetId, documentIds, documentTexts);
    }

    private static async Task<(Guid VersionId, Guid[] DocumentIds, string[] Texts)> AddDocumentsAndPublishAsync(
        DatasetApiUser owner,
        Guid projectId,
        Guid datasetId,
        string[] texts)
    {
        var documentTexts = texts.Length == 0 ? new[] { "این یک متن فارسی برای تحلیل است." } : texts;

        await DatasetApiTestSupport.UpdateVersionMetadataAsync(owner.Client, projectId, datasetId, 1);
        var addResponse = await DatasetApiTestSupport.AddDocumentsAsync(
            owner.Client,
            projectId,
            datasetId,
            1,
            BuildDocumentPayloads(documentTexts));
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);
        var added = await addResponse.ReadJsonAsync();
        var documentIds = added.GetProperty("documentIds").EnumerateArray()
            .Select(item => item.GetGuid())
            .ToArray();

        await DatasetApiTestSupport.ValidateAsync(owner.Client, projectId, datasetId, 1);
        var published = await DatasetApiTestSupport.PublishAsync(owner.Client, projectId, datasetId, 1);

        return (published.GetProperty("id").GetGuid(), documentIds, documentTexts);
    }

    private static object[] BuildDocumentPayloads(string[] texts) =>
        texts.Select((text, index) => (object)new
            {
                externalId = $"doc-{index + 1}",
                title = $"Document {index + 1}",
                text
            })
            .ToArray();

    public static async Task<JsonElement> WaitForRunStatusAsync(
        HttpClient client,
        Guid projectId,
        Guid datasetId,
        int versionNumber,
        Guid runId,
        params string[] expectedStatuses)
    {
        var path = $"{RunsPath(projectId, datasetId, versionNumber)}/{runId}";
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);

        while (true)
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payload = await response.ReadJsonAsync();
            var status = payload.GetProperty("status").GetString();

            if (expectedStatuses.Contains(status, StringComparer.Ordinal))
            {
                return payload;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new XunitException(
                    $"Run {runId} did not reach {string.Join(" or ", expectedStatuses)}; last status was {status}.");
            }

            await Task.Delay(50);
        }
    }
}
