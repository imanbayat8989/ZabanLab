using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.NormalizeText;

public sealed class NormalizeTextCommandHandler
    : IRequestHandler<NormalizeTextCommand, PersianNormalizeResult>
{
    private readonly IPersianNlpClient _client;

    public NormalizeTextCommandHandler(IPersianNlpClient client)
    {
        _client = client;
    }

    public Task<PersianNormalizeResult> Handle(
        NormalizeTextCommand request,
        CancellationToken cancellationToken) =>
        _client.NormalizeAsync(
            new PersianTextRequest(request.Text, request.Options ?? new PersianNlpOptions()),
            cancellationToken);
}
