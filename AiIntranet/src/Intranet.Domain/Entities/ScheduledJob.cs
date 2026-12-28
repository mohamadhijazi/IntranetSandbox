using System.Text.Json;

namespace Intranet.Domain.Entities;

public sealed record JobDefinition(
    string Name, string Action, string? Cron = null, int? IntervalMinutes = null,
    DateTimeOffset? RunAtUtc = null, Guid? ListId = null, Guid? ItemId = null,
    JsonElement? Fields = null, string? Subject = null, string? Body = null,
    string[]? Recipients = null, string? Provider = null, string? Model = null, string? Prompt = null,
    Guid? ConnectorId = null, string? ConnectorOperation = null, JsonElement? ConnectorInput = null);

public sealed record JobRun(Guid Id, string Trigger, DateTimeOffset StartedUtc, string Status = "Running",
    DateTimeOffset? FinishedUtc = null, string? Message = null);

public sealed record ScheduledJob(Guid Id, Guid SiteId, Guid? SubsiteId, Guid? AppId, Guid CreatedByUserId,
    JobDefinition Definition, DateTimeOffset CreatedUtc, DateTimeOffset? NextRunUtc)
{
    public string RunAsScope => "Creator";
    public string? TokenPrefix { get; init; }
    public long Revision { get; init; }
    public string State { get; init; } = "Enabled";
    public Guid? ApprovedByUserId { get; init; }
    public string? QueuedTrigger { get; init; }
    public JobRun? Running { get; init; }
    public bool CancelRequested { get; init; }
    public JobRun[] History { get; init; } = [];

    // A crashed worker leaves a claim. Inspect it after the lease, never replay an uncertain write.
    public long? WakeAt => Running is not null ? Running.StartedUtc.AddMinutes(10).ToUnixTimeMilliseconds()
        : State != "Enabled" ? null : QueuedTrigger is not null ? 0 : NextRunUtc?.ToUnixTimeMilliseconds();
}
