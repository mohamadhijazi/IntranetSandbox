using Intranet.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;

namespace Intranet.Worker;

/// <summary>Runs durable platform jobs in-process by default and uses database leases across instances.</summary>
public sealed class SystemJobsHostedService(
    IServiceScopeFactory scopeFactory,
    Func<bool> ready,
    ILogger<SystemJobsHostedService> logger,
    IHostEnvironment environment) : BackgroundService
{
    private readonly string _owner = $"{environment.EnvironmentName}:{Environment.MachineName}:{Guid.NewGuid():N}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Background job tick failed ({ExceptionType}).", exception.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!ready()) return;
        await using var scope = scopeFactory.CreateAsyncScope();
        var locks = scope.ServiceProvider.GetRequiredService<IJobLockStore>();
        var now = DateTimeOffset.UtcNow;
        const string mailJobId = "system:mail-dispatch";
        if (await locks.TryAcquireAsync(mailJobId, _owner, now, now.AddMinutes(10), cancellationToken))
        {
            try { await scope.ServiceProvider.GetRequiredService<IMailDispatchService>().ProcessBatchAsync(cancellationToken); }
            finally { await locks.ReleaseAsync(mailJobId, _owner, CancellationToken.None); }
        }
        const string webhookJobId = "system:content-webhooks";
        if (await locks.TryAcquireAsync(webhookJobId, _owner, now, now.AddMinutes(10), cancellationToken))
        {
            try
            {
                await scope.ServiceProvider.GetRequiredService<IContentWebhookDispatcher>().ProcessBatchAsync(cancellationToken);
            }
            finally
            {
                await locks.ReleaseAsync(webhookJobId, _owner, CancellationToken.None);
            }
        }
        const string scheduledPublishJobId = "system:scheduled-publish";
        if (await locks.TryAcquireAsync(scheduledPublishJobId, _owner, now, now.AddMinutes(10), cancellationToken))
        {
            try
            {
                await scope.ServiceProvider.GetRequiredService<IListItemVersioningService>()
                    .PublishDueScheduledAsync(DateTimeOffset.UtcNow, $"job-{Guid.NewGuid():N}", cancellationToken);
            }
            finally
            {
                await locks.ReleaseAsync(scheduledPublishJobId, _owner, CancellationToken.None);
            }
        }

        var rotation = scope.ServiceProvider.GetService<ICredentialRotationService>();
        if (rotation is null) return;
        const string jobId = "system:credential-rotation";
        if (!await locks.TryAcquireAsync(jobId, _owner, now, now.AddMinutes(10), cancellationToken)) return;
        try
        {
            await rotation.RevokeExpiredGraceCredentialsAsync(cancellationToken);
            var accounts = scope.ServiceProvider.GetRequiredService<IManagedAccountStore>();
            foreach (var account in await accounts.GetDueAccountsAsync(DateTimeOffset.UtcNow, cancellationToken))
                await rotation.RotateAsync(account.Id, cancellationToken);
        }
        finally
        {
            await locks.ReleaseAsync(jobId, _owner, CancellationToken.None);
        }
    }
}
