namespace ZabanLab.Application.Common.Messaging;

/// <summary>
/// Handles one request type. Handlers contain use-case orchestration, not infrastructure details.
/// </summary>
public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Marker type for requests that return nothing meaningful.
/// </summary>
public readonly record struct Unit
{
    public static Unit Value => default;
}
