using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.TokenizeText;

public sealed class TokenizeTextCommandHandler
    : IRequestHandler<TokenizeTextCommand, PersianTokenizeResult>
{
    private readonly IPersianNlpClient _client;

    public TokenizeTextCommandHandler(IPersianNlpClient client)
    {
        _client = client;
    }

    public Task<PersianTokenizeResult> Handle(
        TokenizeTextCommand request,
        CancellationToken cancellationToken) =>
        _client.TokenizeAsync(
            new PersianTextRequest(request.Text, request.Options ?? new PersianNlpOptions()),
            cancellationToken);
}
