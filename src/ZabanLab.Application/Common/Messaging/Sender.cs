using System.Reflection;
using System.Runtime.ExceptionServices;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Application.Common.Exceptions;

namespace ZabanLab.Application.Common.Messaging;

/// <summary>
/// Resolves the handler for a request, runs all FluentValidation validators for it,
/// and then calls the handler. Validation runs in the same scope as the handler.
/// </summary>
internal sealed class Sender : ISender
{
    private static readonly MethodInfo ValidateRequestMethod =
        typeof(Sender).GetMethod(nameof(ValidateRequestAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly IServiceProvider _services;

    public Sender(IServiceProvider services)
    {
        _services = services;
    }

    public async Task<TResponse> SendAsync<TResponse>(
        IRequest<TResponse> request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var requestType = request.GetType();

        await ValidateAsync(request, requestType, cancellationToken).ConfigureAwait(false);

        var handlerType = typeof(IRequestHandler<,>).MakeGenericType(requestType, typeof(TResponse));
        var handler = _services.GetService(handlerType)
            ?? throw new InvalidOperationException($"No handler is registered for {requestType.Name}.");

        var handleMethod = handlerType.GetMethod("Handle")!;

        try
        {
            return await ((Task<TResponse>)handleMethod.Invoke(handler, [request, cancellationToken])!).ConfigureAwait(false);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw; // Unreachable: Throw() always throws.
        }
    }

    private async Task ValidateAsync(object request, Type requestType, CancellationToken cancellationToken)
    {
        var task = (Task)ValidateRequestMethod.MakeGenericMethod(requestType)
            .Invoke(this, [request, cancellationToken])!;

        await task.ConfigureAwait(false);
    }

    private async Task ValidateRequestAsync<TRequest>(TRequest request, CancellationToken cancellationToken)
        where TRequest : class
    {
        var validators = _services.GetServices<IValidator<TRequest>>().ToArray();

        if (validators.Length == 0)
        {
            return;
        }

        var context = new ValidationContext<TRequest>(request);
        var failures = new List<FluentValidation.Results.ValidationFailure>();

        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(context, cancellationToken).ConfigureAwait(false);
            failures.AddRange(result.Errors);
        }

        if (failures.Count == 0)
        {
            return;
        }

        var errors = failures
            .Where(failure => failure is not null)
            .GroupBy(failure => failure.PropertyName)
            .ToDictionary(
                group => group.Key,
                group => group.Select(failure => failure.ErrorMessage).Distinct().ToArray());

        throw new RequestValidationException(errors);
    }
}
