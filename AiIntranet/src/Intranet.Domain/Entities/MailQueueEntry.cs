namespace Intranet.Domain.Entities;

public sealed class MailQueueEntry
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public required Guid RequestedByUserId { get; init; }
    public required IReadOnlyList<string> Recipients { get; init; }
    public required string Subject { get; init; }
    public required string HtmlBody { get; init; }
    public required string TextBody { get; init; }
    public required string Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? NextAttemptUtc { get; set; }
    public string? LastErrorCode { get; set; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentUtc { get; set; }
}
