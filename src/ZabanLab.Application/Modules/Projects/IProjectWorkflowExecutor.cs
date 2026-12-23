namespace ZabanLab.Application.Modules.Projects;

/// <summary>
/// Runs project workflow changes inside one database transaction. The project-lock method
/// takes a row lock on the project, so membership changes and review submission cannot race.
/// </summary>
public interface IProjectWorkflowExecutor
{
    Task<T> ExecuteWithProjectLockAsync<T>(
        Guid projectId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);

    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);
}
