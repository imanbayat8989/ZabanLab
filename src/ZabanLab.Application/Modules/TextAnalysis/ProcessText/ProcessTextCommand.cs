using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.ProcessText;

public sealed record ProcessTextCommand(
    string Text,
    PersianNlpOptions? Options = null) : ICommand<PersianProcessResult>;
