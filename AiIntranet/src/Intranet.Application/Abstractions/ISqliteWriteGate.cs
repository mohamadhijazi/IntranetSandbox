namespace Intranet.Application.Abstractions;

public interface ISqliteWriteGate
{
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct);
}
