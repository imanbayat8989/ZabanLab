namespace ZabanLab.Application.Common.Messaging;

/// <summary>
/// A request that a single handler processes. This is the application's own lightweight
/// replacement for MediatR: no external dependency, one handler per request type.
/// </summary>
/// <typeparam name="TResponse">The type the handler returns.</typeparam>
public interface IRequest<out TResponse>
{
}

/// <summary>
/// A request that changes state.
/// </summary>
public interface ICommand<out TResponse> : IRequest<TResponse>
{
}

/// <summary>
/// A request that only reads state.
/// </summary>
public interface IQuery<out TResponse> : IRequest<TResponse>
{
}
