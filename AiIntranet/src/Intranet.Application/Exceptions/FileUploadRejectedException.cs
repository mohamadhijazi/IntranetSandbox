namespace Intranet.Application.Exceptions;

public sealed class FileUploadRejectedException(string code, string safeMessage) : Exception(safeMessage)
{
    public string Code { get; } = code;
}
