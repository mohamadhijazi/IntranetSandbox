using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Contracts;
using Intranet.Domain.Entities;

namespace Intranet.Web.Middleware;

public sealed class GlobalExceptionMiddleware(
    RequestDelegate next,
    ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
            {
                logger.LogWarning("Request failed after response already started. CorrelationId={CorrelationId}", context.TraceIdentifier);
                return;
            }
            if (exception is Intranet.Application.Exceptions.FileUploadRejectedException upload)
            {
                var status = upload.Code is "FILE_SIZE_INVALID" or "FILE_SIZE_MISMATCH"
                    ? StatusCodes.Status413PayloadTooLarge
                    : StatusCodes.Status422UnprocessableEntity;
                context.Response.Clear();
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/problem+json";
                await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
                {
                    Type = "https://intranet.local/errors/file-upload",
                    Title = "The file upload was rejected.",
                    Status = status,
                    Code = upload.Code,
                    Detail = upload.Message,
                    CorrelationId = context.TraceIdentifier
                }, cancellationToken: context.RequestAborted);
                return;
            }
            if (exception is Intranet.Application.Exceptions.AiQuotaExceededException)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers["Retry-After"] = "60";
                context.Response.ContentType = "application/problem+json";
                await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
                {
                    Title = "AI usage quota exceeded.", Status = StatusCodes.Status429TooManyRequests,
                    Code = "QUOTA_EXCEEDED", Detail = "The AI usage quota has been reached.",
                    CorrelationId = context.TraceIdentifier, RetryAfterSeconds = 60
                }, cancellationToken: context.RequestAborted);
                return;
            }
            // Failures containing credentials or SQL belong in the redacted error store.
            if (exception is JsonException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException or System.ComponentModel.DataAnnotations.ValidationException or DbException ||
                (exception is InvalidOperationException && Redact(exception.Message) == exception.Message))
            {
                var status = exception switch
                {
                    UnauthorizedAccessException => context.User.Identity?.IsAuthenticated == true ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized,
                    KeyNotFoundException => StatusCodes.Status404NotFound,
                    InvalidOperationException => StatusCodes.Status409Conflict,
                    JsonException or ArgumentException or System.ComponentModel.DataAnnotations.ValidationException => StatusCodes.Status422UnprocessableEntity,
                    System.Data.Common.DbException => StatusCodes.Status500InternalServerError,
                    _ => StatusCodes.Status400BadRequest
                };
                context.Response.Clear();
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/problem+json";
                await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
                {
                    Type = "https://intranet.local/errors/request", Title = status switch
                    {
                        StatusCodes.Status401Unauthorized => "Authentication is required.",
                        StatusCodes.Status403Forbidden => "The operation is forbidden.",
                        StatusCodes.Status404NotFound => "The requested resource was not found.",
                        StatusCodes.Status409Conflict => "The request conflicts with the current resource state.",
                        StatusCodes.Status500InternalServerError => "Database error.",
                        _ => "The request is invalid."
                    },
                    Status = status, Code = status switch
                    {
                        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthorized,
                        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
                        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
                        StatusCodes.Status409Conflict => ErrorCodes.Conflict,
                        StatusCodes.Status500InternalServerError => ErrorCodes.DatabaseError,
                        _ => ErrorCodes.ValidationError
                    },
                    Detail = exception is DbException ? "The database could not complete this request." : Redact(exception.Message), CorrelationId = context.TraceIdentifier
                }, cancellationToken: context.RequestAborted);
                return;
            }
            if (exception is Intranet.Application.Exceptions.QuotaExceededException quota)
            {
                context.Response.Clear();
                context.Response.StatusCode = quota.IsFileSizeViolation ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status422UnprocessableEntity;
                context.Response.Headers["X-Quota-Limit"] = quota.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.Headers["X-Quota-Used"] = quota.Used.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.Headers["X-Quota-Remaining"] = Math.Max(0, quota.Limit - quota.Used).ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.ContentType = "application/problem+json";
                await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
                {
                    Type = "https://intranet.local/errors/quota-exceeded", Title = "Quota exceeded.",
                    Status = context.Response.StatusCode, Code = ErrorCodes.QuotaExceeded,
                    Detail = "The requested operation exceeds the configured quota.", CorrelationId = context.TraceIdentifier,
                    Extensions = new Dictionary<string, object> { ["quota"] = quota.QuotaName, ["limit"] = quota.Limit,
                        ["used"] = quota.Used, ["requested"] = quota.Requested }
                }, cancellationToken: context.RequestAborted);
                return;
            }
            if (exception is Intranet.Application.Exceptions.LegalHoldViolationException)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                context.Response.ContentType = "application/problem+json";
                await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
                {
                    Type = "https://intranet.local/errors/legal-hold", Title = "Resource is under legal hold.",
                    Status = StatusCodes.Status409Conflict, Code = ErrorCodes.Conflict,
                    Detail = "The resource cannot be deleted while a legal hold is active.", CorrelationId = context.TraceIdentifier
                }, cancellationToken: context.RequestAborted);
                return;
            }
            if (context.Response.HasStarted)
            {
                logger.LogError("Request failed after the response started. CorrelationId={CorrelationId}", context.TraceIdentifier);
                return;
            }

            var category = Classify(exception);
            var record = CreateRecord(exception, category, context.TraceIdentifier);
            try
            {
                var errorRecordStore = context.RequestServices.GetService<IErrorRecordStore>();
                if (errorRecordStore is null)
                {
                    logger.LogError("No error record store is configured. CorrelationId={CorrelationId}", context.TraceIdentifier);
                }
                else
                {
                    await errorRecordStore.SaveAsync(record, context.RequestAborted);
                }
            }
            catch
            {
                logger.LogError("Failed to persist classified error record. CorrelationId={CorrelationId}", context.TraceIdentifier);
            }

            logger.LogError(
                "Unhandled request error classified as {Category} with severity {Severity}. CorrelationId={CorrelationId}",
                record.Category,
                record.Severity,
                record.CorrelationId);

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/problem+json";
            await JsonSerializer.SerializeAsync(context.Response.Body, new ApiProblemDetails
            {
                Type = "https://intranet.local/errors/internal",
                Title = "An unexpected error occurred.",
                Status = StatusCodes.Status500InternalServerError,
                Code = ErrorCodes.InternalError,
                Detail = "Use the correlation ID to contact your administrator.",
                CorrelationId = context.TraceIdentifier
            }, cancellationToken: context.RequestAborted);
        }
    }

    private static ErrorRecord CreateRecord(Exception exception, string category, string correlationId)
    {
        var normalizedFrames = string.Join('\n', (exception.StackTrace ?? string.Empty)
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(frame => Regex.Replace(frame.Trim(), @":line\s+\d+", string.Empty, RegexOptions.CultureInvariant)));
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedFrames)));

        return new ErrorRecord
        {
            Id = Guid.NewGuid(),
            CorrelationId = correlationId,
            Category = category,
            Severity = category is "Database" or "Unhandled" ? "Critical" : "Error",
            ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
            RedactedMessage = Redact(exception.Message),
            StackFingerprint = fingerprint,
            OccurredAt = DateTimeOffset.UtcNow
        };
    }

    private static string Classify(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "Auth",
        DbException => "Database",
        HttpRequestException => "ExternalConnector",
        ArgumentException or System.ComponentModel.DataAnnotations.ValidationException => "Validation",
        _ when exception.GetType().Name.Contains("Ai", StringComparison.OrdinalIgnoreCase) => "AI",
        _ => "Unhandled"
    };

    private static string Redact(string value)
    {
        var redacted = Regex.Replace(value, @"(?i)\b(password|passwd|secret|token|api[_-]?key|connectionstring)\b\s*[:=]\s*[^;\s,]+", "$1=[REDACTED]");
        redacted = Regex.Replace(redacted, @"(?i)\bBearer\s+[^\s,;]+", "Bearer [REDACTED]");
        redacted = Regex.Replace(redacted, @"(?i)(Data Source|Server|Host|User Id|Username)\s*=\s*[^;]+", "$1=[REDACTED]");
        redacted = Regex.Replace(redacted, @"(?is)\b(SELECT|INSERT\s+INTO|UPDATE\s+|DELETE\s+FROM|CREATE\s+|ALTER\s+|DROP\s+).*", "[SQL REDACTED]");
        return redacted;
    }
}
