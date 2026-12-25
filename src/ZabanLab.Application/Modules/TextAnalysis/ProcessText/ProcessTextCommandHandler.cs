using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.ProcessText;

public sealed class ProcessTextCommandHandler
    : IRequestHandler<ProcessTextCommand, PersianProcessResult>
{
    private readonly IPersianNlpClient _client;

    public ProcessTextCommandHandler(IPersianNlpClient client)
    {
        _client = client;
    }

    public Task<PersianProcessResult> Handle(
        ProcessTextCommand request,
        CancellationToken cancellationToken) =>
        _client.ProcessAsync(
            new PersianTextRequest(request.Text, request.Options ?? new PersianNlpOptions()),
            cancellationToken);
}
