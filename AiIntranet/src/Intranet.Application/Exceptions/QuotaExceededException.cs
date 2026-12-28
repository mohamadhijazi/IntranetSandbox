namespace Intranet.Application.Exceptions;

public sealed class QuotaExceededException(string quotaName, long limit, long used, long requested, bool fileSize) : Exception("The requested operation exceeds the configured quota.")
{
    public string QuotaName { get; } = quotaName;
    public long Limit { get; } = limit;
    public long Used { get; } = used;
    public long Requested { get; } = requested;
    public bool IsFileSizeViolation { get; } = fileSize;
}
