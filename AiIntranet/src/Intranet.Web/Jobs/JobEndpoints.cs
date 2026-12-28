using System.Security.Claims;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Web.Middleware;
using Intranet.Worker;
using Microsoft.Extensions.Options;

namespace Intranet.Web.Jobs;

public static class JobEndpoints
{
    public static void MapJobs(this RouteGroupBuilder group, bool admin = false)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<JobAccess>().AuthorizeAsync(http, admin);
            http.Response.Headers.CacheControl = "private, no-store";
            return await next(context);
        });
        group.MapGet("", async (JobAccess jobs, CancellationToken ct) => Results.Ok(await jobs.ListAsync(ct)));
        group.MapGet("/{id:guid}", async (Guid id, JobAccess jobs, CancellationToken ct) =>
            Results.Ok(JobAccess.Describe(await jobs.GetAsync(id, ct))));
        group.MapGet("/{id:guid}/history", async (Guid id, JobAccess jobs, CancellationToken ct) =>
            Results.Ok((await jobs.GetAsync(id, ct)).History));
        group.MapGet("/{id:guid}/dead-letters", async (Guid id, JobAccess jobs, CancellationToken ct) =>
            Results.Ok((await jobs.GetAsync(id, ct)).History.Where(r => r.Status == "Failed")));
        if (!admin)
            group.MapPost("", async (JobDefinition definition, JobAccess jobs, CancellationToken ct) =>
                await jobs.CreateAsync(definition, ct));
        else
            group.MapGet("/status", async (PortalStore store, IOptions<WorkerOptions> options, TimeProvider clock, CancellationToken ct) =>
            {
                var poll = await store.SettingAsync<SchedulerPoll>(SchedulerPoll.Key, ct);
                return Results.Ok(new
                {
                    configuredMode = options.Value.Mode, lastPollUtc = poll?.CheckedUtc, lastWorkerMode = poll?.Mode,
                    recent = poll is not null && poll.CheckedUtc >= clock.GetUtcNow().AddMinutes(-2)
                });
            });
        group.MapPost("/{id:guid}/{command}", async (Guid id, string command, JobAccess jobs, CancellationToken ct) =>
            command == "delete" ? Results.NotFound() : await jobs.ChangeAsync(id, command, ct));
        group.MapDelete("/{id:guid}", async (Guid id, JobAccess jobs, CancellationToken ct) =>
            await jobs.ChangeAsync(id, "delete", ct));
    }
}

public sealed class JobAccess(SiteScope site, ScheduledJobStore store, JobActions actions, JobScheduler scheduler,
    TimeProvider clock, IUserAccountStore users)
{
    private bool _admin;
    private Guid _actor;
    private Guid? _app;
    private string? _prefix;

    public async Task AuthorizeAsync(HttpContext http, bool admin)
    {
        _admin = admin;
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out _actor) ||
            http.User.FindFirstValue("principal_type") == "service_account")
            throw new UnauthorizedAccessException("A user account is required.");
        if (_admin)
        {
            if (await users.FindByIdAsync(_actor, http.RequestAborted) is not { IsActive: true } user ||
                !user.Roles.Contains("GlobalAdmin", StringComparer.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Administrator access is required.");
            return;
        }
        _prefix = http.User.FindFirstValue("pat_prefix");
        if (http.Request.RouteValues["appId"] is string key)
        {
            _app = Guid.Parse(key);
            await actions.RequirePublishedAppAsync(site.Site.Id, site.SubsiteId, _app.Value, _actor, http.RequestAborted);
        }
    }

    public static object Describe(ScheduledJob job) => new
    {
        job.Id, job.SiteId, job.SubsiteId, job.AppId, job.CreatedByUserId, job.RunAsScope,
        job.Definition, job.CreatedUtc, job.NextRunUtc, job.State, job.ApprovedByUserId, job.QueuedTrigger,
        job.Running, job.CancelRequested, lastStatus = job.History.FirstOrDefault()?.Status,
        failures = job.History.Count(r => r.Status == "Failed")
    };

    private bool CanAccess(ScheduledJob job) => _admin ||
        job.SiteId == site.Site.Id && job.SubsiteId == site.SubsiteId && job.CreatedByUserId == _actor &&
        (_app is null || job.AppId == _app);

    public async Task<object[]> ListAsync(CancellationToken ct) =>
        (await store.ListAsync(_admin ? null : site.Site.Id, _admin ? null : _actor, _app, ct))
        .Where(CanAccess).Select(Describe).ToArray();

    public async Task<ScheduledJob> GetAsync(Guid id, CancellationToken ct)
    {
        var job = await store.GetAsync(id, ct);
        return job is not null && CanAccess(job) ? job : throw new KeyNotFoundException("Job not found.");
    }

    public async Task<IResult> CreateAsync(JobDefinition definition, CancellationToken ct)
    {
        if (JsonSerializer.SerializeToUtf8Bytes(definition).Length > 100_000)
            throw new ArgumentException("The job definition is too large.");
        var now = clock.GetUtcNow();
        var next = JobSchedule.First(definition, now);
        var job = new ScheduledJob(Guid.NewGuid(), site.Site.Id, site.SubsiteId, _app, _actor,
            definition with { Name = definition.Name.Trim() }, now, next)
        {
            State = definition.Action is "RunApprovedAiPrompt" or "InvokeConnector" ? "PendingApproval" : "Enabled",
            TokenPrefix = _prefix
        };
        await actions.ProcessAsync(job, null, ct);
        await store.InsertAsync(job, ct);
        var path = site.Api + (_app is null ? "" : $"/apps/{_app:D}") + "/jobs/" + job.Id;
        return Results.Created(path, Describe(job));
    }

    public async Task<IResult> ChangeAsync(Guid id, string command, CancellationToken ct)
    {
        var job = await GetAsync(id, ct);
        if (!_admin && command is "approve" or "disable" or "enable") return Results.Forbid();
        var idle = job.Running is null && job.QueuedTrigger is null;
        var enabled = job.State == "Enabled";
        var now = clock.GetUtcNow();
        var next = job.NextRunUtc;
        if (command is "approve" or "resume" or "enable" && next <= now && job.Definition.RunAtUtc is null)
            next = JobSchedule.Next(job.Definition, now);
        var changed = command switch
        {
            "approve" when job.State == "PendingApproval" => job with { State = "Enabled", ApprovedByUserId = _actor, NextRunUtc = next },
            "pause" when enabled => job with { State = "Paused", QueuedTrigger = null },
            "disable" when job.State is "Enabled" or "Paused" or "Completed" => job with { State = "Disabled", QueuedTrigger = null },
            "resume" when job.State == "Paused" => job with { State = next is null ? "Completed" : "Enabled", NextRunUtc = next },
            "enable" when job.State == "Disabled" => job with { State = next is null ? "Completed" : "Enabled", NextRunUtc = next },
            "run" when enabled && idle => job with { QueuedTrigger = "Manual" },
            "retry" when idle && (enabled || job.State == "Completed") && job.History.FirstOrDefault()?.Status == "Failed"
                => job with { State = "Enabled", QueuedTrigger = "Retry" },
            "cancel" when job.Running is not null => job with { CancelRequested = true },
            "cancel" when job.QueuedTrigger is not null => job with { QueuedTrigger = null, State = next is null ? "Completed" : job.State },
            "delete" when job.Running is null => job,
            _ => throw new InvalidOperationException("The command is unavailable in the current job state.")
        };
        if (command is "approve" or "run" or "retry" or "resume" or "enable")
            await actions.ProcessAsync(job, null, ct);
        if (!await store.ChangeAsync(changed, command == "delete", ct))
            throw new InvalidOperationException("Job changed. Refresh and try again.");
        if (changed.CancelRequested && changed.Running is { } run) scheduler.Cancel(run.Id);
        return command == "delete" ? Results.NoContent() : Results.Ok(Describe(changed));
    }
}
