using ZabanLab.Application.Common.Abstractions;

namespace ZabanLab.Infrastructure.Services;

/// <summary>
/// Real clock in UTC.
/// </summary>
public sealed class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
