namespace Intranet.Application.Exceptions;

public sealed class LegalHoldViolationException() : Exception("The resource is protected by an active legal hold.");
