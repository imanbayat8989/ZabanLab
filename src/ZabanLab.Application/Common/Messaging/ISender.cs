namespace ZabanLab.Application.Common.Messaging;

/// <summary>
/// Dispatches a request to its handler, after validation.
/// </summary>
public interface ISender
{
    Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
}
