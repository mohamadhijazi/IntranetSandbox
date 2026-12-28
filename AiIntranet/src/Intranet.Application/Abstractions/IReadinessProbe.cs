namespace Intranet.Application.Abstractions;

public interface IReadinessProbe
{
    string Name { get; }

    Task<bool> CheckAsync(CancellationToken ct);
}
