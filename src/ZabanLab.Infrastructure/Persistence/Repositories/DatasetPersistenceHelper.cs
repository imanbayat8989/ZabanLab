using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZabanLab.Application.Common.Exceptions;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

internal static class DatasetPersistenceHelper
{
    public static async Task SaveChangesAsync(
        ZabanLabDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (HasUniqueViolation(exception))
        {
            throw new ConflictException(
                "The dataset operation conflicts with existing data.");
        }
    }

    private static bool HasUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return true;
            }
        }

        return false;
    }
}
