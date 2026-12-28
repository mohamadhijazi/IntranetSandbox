using Intranet.Application.Abstractions;

namespace Intranet.Providers;

public sealed class SqliteWriteGate : ISqliteWriteGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct);
        try
        {
            return await operation(ct);
        }
        finally
        {
            _semaphore.Release();
        }
    }
}

public sealed class PassThroughSqliteWriteGate : ISqliteWriteGate
{
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct) => operation(ct);
}
