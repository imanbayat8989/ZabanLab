using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.GetTextStatistics;

public sealed record GetTextStatisticsQuery(
    string Text,
    PersianNlpOptions? Options = null,
    bool IncludeTopWords = false,
    int TopWordsLimit = PersianNlpLimits.DefaultTopWordsLimit)
    : IQuery<PersianStatisticsResult>;
