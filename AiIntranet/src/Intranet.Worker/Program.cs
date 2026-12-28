using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Providers;
using Intranet.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder.AddJobDependencies();
builder.Services.Configure<WorkerOptions>(options => options.Mode = WorkerOptions.Dedicated);
builder.Services.AddSqliteWriteGate(inProcess: true);
builder.Services.AddSingleton<IRequestAuditContext, WorkerContext>();
builder.Services.AddSingleton<ICredentialRotationAuthorizer, WorkerContext>();
builder.Services.AddSingleton<Func<bool>>(() => true);
builder.Services.AddIntranetWorkerServices();

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Intranet.Worker");
if (host.Services.GetRequiredService<IDatabaseConfigurationService>().Current is null)
    throw new InvalidOperationException("Configure the worker with the web host's core database or shared Database:DataDirectory.");

// The web host owns migrations and initial administrator setup.
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var ct = lifetime.ApplicationStopping;
while (!ct.IsCancellationRequested)
{
    try
    {
        await using var db = await host.Services.GetRequiredService<IDbConnectionFactory>().CreateCoreConnectionAsync(ct);
        if ((await FirstRunStore.ReadAsync(db, ct)).Complete) break;
    }
    catch (System.Data.Common.DbException ex)
    {
        logger.LogWarning("Waiting for the web host to initialize the database ({ErrorType}).", ex.GetType().Name);
    }
    await Task.Delay(TimeSpan.FromSeconds(10), ct);
}
await host.RunAsync();

internal sealed class WorkerContext : IRequestAuditContext, ICredentialRotationAuthorizer
{
    public string CorrelationId => "scheduler";
    public string? ActorId => null;
    public string ActorType => "Service";
    public string? SourceIp => null;
    public Task EnsureAuthorizedAsync(CancellationToken ct) => Task.CompletedTask;
}
