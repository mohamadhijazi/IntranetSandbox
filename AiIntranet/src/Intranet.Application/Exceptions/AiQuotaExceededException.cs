namespace Intranet.Application.Exceptions;

public sealed class AiQuotaExceededException : Exception
{
    public AiQuotaExceededException() : base("The AI usage quota has been reached.") { }
}
