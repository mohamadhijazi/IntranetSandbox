using Cronos;
using Intranet.Domain.Entities;

namespace Intranet.Worker;

public static class JobSchedule
{
    public static DateTimeOffset First(JobDefinition definition, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(definition.Name) || definition.Name.Length > 120 || definition.Name.Any(char.IsControl))
            throw new ArgumentException("Enter a job name of up to 120 characters.");
        if (new[] { definition.Cron is not null, definition.IntervalMinutes.HasValue, definition.RunAtUtc.HasValue }.Count(x => x) != 1)
            throw new ArgumentException("Choose exactly one schedule.");
        if (definition.RunAtUtc is { } once)
            return once > now ? once.ToUniversalTime() : throw new ArgumentException("Choose a future run time.");
        if (definition.IntervalMinutes is < 1 or > 525600)
            throw new ArgumentException("The interval must be between 1 and 525600 minutes.");
        return Next(definition, now) ?? throw new ArgumentException("The schedule has no future occurrence.");
    }

    public static DateTimeOffset? Next(JobDefinition definition, DateTimeOffset now)
    {
        if (definition.RunAtUtc is not null) return null;
        if (definition.IntervalMinutes is int interval) return now.AddMinutes(interval);
        var cron = definition.Cron;
        if (cron is { Length: <= 128 } && cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length == 5)
        {
            try { return CronExpression.Parse(cron, CronFormat.Standard).GetNextOccurrence(now, TimeZoneInfo.Utc); }
            catch (CronFormatException) { }
        }
        throw new ArgumentException("Enter a five-field cron expression in UTC, for example 0 9 * * MON-FRI.");
    }
}
