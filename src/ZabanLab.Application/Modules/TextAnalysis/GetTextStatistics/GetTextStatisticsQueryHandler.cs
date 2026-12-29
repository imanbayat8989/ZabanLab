using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.GetTextStatistics;

public sealed class GetTextStatisticsQueryHandler
    : IRequestHandler<GetTextStatisticsQuery, PersianStatisticsResult>
{
    private readonly IPersianNlpClient _client;

    public GetTextStatisticsQueryHandler(IPersianNlpClient client)
    {
        _client = client;
    }

    public Task<PersianStatisticsResult> Handle(
        GetTextStatisticsQuery request,
        CancellationToken cancellationToken) =>
        _client.GetStatisticsAsync(
            new PersianStatisticsRequest(
                request.Text,
                request.Options ?? new PersianNlpOptions(),
                request.IncludeTopWords,
                request.TopWordsLimit),
            cancellationToken);
}
