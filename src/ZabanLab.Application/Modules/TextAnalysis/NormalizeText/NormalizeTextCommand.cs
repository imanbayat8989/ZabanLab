using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.NormalizeText;

/// <summary>
/// Normalizes Persian text without storing it.
/// </summary>
public sealed record NormalizeTextCommand(
    string Text,
    PersianNlpOptions? Options = null) : ICommand<PersianNormalizeResult>;
