using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intranet.Worker;

public sealed class JobSchedulerHostedService(Func<bool> ready, JobScheduler scheduler,
    ILogger<JobSchedulerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            try { if (ready()) await scheduler.TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError("Scheduler poll failed ({ErrorType}).", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public sealed record SchedulerPoll(string Mode, DateTimeOffset CheckedUtc)
{
    public const string Key = "scheduler/last-poll";
}

public sealed class JobScheduler(IServiceScopeFactory scopes, TimeProvider clock, IOptions<WorkerOptions> options, ILogger<JobScheduler> logger)
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _running = new();
    private long _lastReport;

    public void Cancel(Guid runId)
    {
        if (!_running.TryGetValue(runId, out var source)) return;
        try { source.Cancel(); }
        catch (ObjectDisposedException) { } // Completion won the race.
    }

    public async Task TickAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var now = clock.GetUtcNow();
        var due = await scope.ServiceProvider.GetRequiredService<ScheduledJobStore>().DueAsync(now, ct);
        var previous = Interlocked.Read(ref _lastReport);
        if (now.ToUnixTimeSeconds() - previous >= 60 &&
            Interlocked.CompareExchange(ref _lastReport, now.ToUnixTimeSeconds(), previous) == previous)
        {
            try
            {
                await scope.ServiceProvider.GetRequiredService<PortalStore>().SaveSettingAsync(
                    SchedulerPoll.Key, new SchedulerPoll(options.Value.Mode, now), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Could not record scheduler poll ({ErrorType}).", ex.GetType().Name);
            }
        }
        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (id, token) =>
            {
                try { await RunAsync(id, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { logger.LogError("Could not process scheduled job {JobId} ({ErrorType}).", id, ex.GetType().Name); }
            });
    }

    private async Task RunAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var store = services.GetRequiredService<ScheduledJobStore>();
        var locks = services.GetRequiredService<IJobLockStore>();
        var owner = Guid.NewGuid().ToString("N");
        var now = clock.GetUtcNow();
        if (!await locks.TryAcquireAsync(id.ToString("D"), owner, now, now.AddMinutes(10), ct)) return;
        try
        {
            var job = await store.GetAsync(id, ct);
            now = clock.GetUtcNow();
            if (job?.WakeAt is not long wake || wake > now.ToUnixTimeMilliseconds()) return;
            if (job.Running is { } abandoned)
            {
                await FinishAsync(services, store, job, abandoned with
                {
                    Status = "Failed", Message = "Worker interrupted. Check for side effects before retrying."
                });
                return;
            }
            var run = new JobRun(Guid.NewGuid(), job.QueuedTrigger ?? "Scheduled", now);
            // Coalesce missed ticks. A manual run does not move a future scheduled occurrence.
            job = job with
            {
                Running = run, QueuedTrigger = null,
                NextRunUtc = job.NextRunUtc <= now ? JobSchedule.Next(job.Definition, now) : job.NextRunUtc
            };
            if (!await store.ChangeAsync(job, false, ct)) return;
            using var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
            source.CancelAfter(TimeSpan.FromMinutes(5));
            _running[run.Id] = source;
            using var monitor = new CancellationTokenSource();
            var watcher = WatchCancellationAsync(store, id, run.Id, source, monitor.Token);
            try
            {
                if ((await store.GetAsync(id, source.Token))?.CancelRequested != false) source.Cancel();
                source.Token.ThrowIfCancellationRequested();
                var message = await services.GetRequiredService<JobActions>().ProcessAsync(job, run.Id, source.Token);
                run = run with { Status = "Succeeded", Message = message };
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested)
            {
                var cancelled = (await store.GetAsync(id, CancellationToken.None))?.CancelRequested == true;
                run = run with { Status = cancelled ? "Cancelled" : "Failed",
                    Message = cancelled ? "Cancellation requested." : "Run timed out or worker stopped. Check before retrying." };
            }
            catch (Exception ex)
            {
                logger.LogWarning("Scheduled job {JobId} failed ({ErrorType}).", id, ex.GetType().Name);
                run = run with { Status = "Failed", Message = ex switch
                {
                    UnauthorizedAccessException => "The creator no longer has permission to run this action.",
                    KeyNotFoundException => "The site, published app or target is unavailable.",
                    ValidationException or ArgumentException => "Check the job inputs and current field rules.",
                    Intranet.Application.Exceptions.AiQuotaExceededException => "The AI quota was reached.",
                    _ => $"Action failed ({ex.GetType().Name}). Check configuration and target state."
                }};
            }
            finally
            {
                _running.TryRemove(run.Id, out _);
                monitor.Cancel();
                await watcher;
            }
            await FinishAsync(services, store, job, run);
        }
        finally { await locks.ReleaseAsync(id.ToString("D"), owner, CancellationToken.None); }
    }

    // A dedicated worker cannot see the web process's in-memory cancellation token.
    private async Task WatchCancellationAsync(ScheduledJobStore store, Guid id, Guid runId,
        CancellationTokenSource source, CancellationToken stop)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (await timer.WaitForNextTickAsync(stop))
            {
                var current = await store.GetAsync(id, stop);
                if (current?.Running?.Id == runId && !current.CancelRequested) continue;
                source.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { logger.LogWarning("Cancellation poll failed for {JobId} ({ErrorType}).", id, ex.GetType().Name); }
    }

    private async Task FinishAsync(IServiceProvider services, ScheduledJobStore store, ScheduledJob job, JobRun run)
    {
        var ct = CancellationToken.None;
        run = run with { FinishedUtc = clock.GetUtcNow() };
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await store.GetAsync(job.Id, ct);
            if (current?.Running?.Id != run.Id) return;
            var finished = current with
            {
                Running = null, CancelRequested = false, History = [run, .. current.History.Take(49)],
                State = current.State == "Enabled" && current.NextRunUtc is null ? "Completed" : current.State
            };
            if (!await store.ChangeAsync(finished, false, ct)) continue;
            await services.GetRequiredService<IAuditService>().RecordAsync(new AuditEntry
            {
                Id = Guid.NewGuid(), ActorType = "User", ActorId = job.CreatedByUserId.ToString("D"),
                Action = "jobs." + job.Definition.Action, TargetType = "ScheduledJob", TargetId = job.Id.ToString("D"),
                SiteId = job.SiteId, Scope = job.RunAsScope, CorrelationId = run.Id.ToString("D"),
                Outcome = run.Status, TimestampUtc = run.FinishedUtc.Value, SanitizedDetailsJson = "{}"
            }, ct);
            return;
        }
        throw new InvalidOperationException("Job completion conflicted with another change.");
    }
}
