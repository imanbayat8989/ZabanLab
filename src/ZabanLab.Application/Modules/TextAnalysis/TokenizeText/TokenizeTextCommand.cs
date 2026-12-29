using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.TokenizeText;

public sealed record TokenizeTextCommand(
    string Text,
    PersianNlpOptions? Options = null) : ICommand<PersianTokenizeResult>;
