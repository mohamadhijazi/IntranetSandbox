using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Web.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Intranet.Tests.Unit;

public sealed class GlobalExceptionMiddlewareTests
{
    [Fact]
    public async Task Returns_generic_problem_and_persists_redacted_classified_error()
    {
        var store = new RecordingErrorRecordStore();
        var services = new ServiceCollection()
            .AddSingleton<IErrorRecordStore>(store)
            .BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };
        context.TraceIdentifier = "correlation-123";
        context.Response.Body = new MemoryStream();

        var middleware = new GlobalExceptionMiddleware(
            _ => throw new InvalidOperationException("password=topsecret Bearer abc123 SELECT * FROM Users"),
            NullLogger<GlobalExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        var body = document.RootElement.GetRawText();
        Assert.Contains("INTERNAL_ERROR", body, StringComparison.Ordinal);
        Assert.Contains("correlation-123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret", body, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", body, StringComparison.Ordinal);

        var record = Assert.Single(store.Records);
        Assert.Equal("Unhandled", record.Category);
        Assert.Equal("Critical", record.Severity);
        Assert.Equal("correlation-123", record.CorrelationId);
        Assert.DoesNotContain("topsecret", record.RedactedMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", record.RedactedMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", record.RedactedMessage, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(record.StackFingerprint));
    }

    [Fact]
    public async Task Correlation_middleware_accepts_valid_ids_and_replaces_invalid_ids()
    {
        var middleware = new CorrelationIdMiddleware(
            context => context.Response.StartAsync(),
            NullLogger<CorrelationIdMiddleware>.Instance);
        var validContext = new DefaultHttpContext();
        validContext.Request.Headers["X-Correlation-Id"] = "trace-123";

        await middleware.InvokeAsync(validContext);

        Assert.Equal("trace-123", validContext.TraceIdentifier);
        Assert.Equal("trace-123", validContext.Response.Headers["X-Correlation-Id"]);

        var invalidContext = new DefaultHttpContext();
        invalidContext.Request.Headers["X-Correlation-Id"] = "bad id/with spaces";

        await middleware.InvokeAsync(invalidContext);

        Assert.Matches("^[A-Fa-f0-9]{32}$", invalidContext.TraceIdentifier);
        Assert.Equal(invalidContext.TraceIdentifier, invalidContext.Response.Headers["X-Correlation-Id"]);
    }

    private sealed class RecordingErrorRecordStore : IErrorRecordStore
    {
        public List<ErrorRecord> Records { get; } = [];

        public Task SaveAsync(ErrorRecord record, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ErrorRecord>> GetErrorRecordsAsync(string? correlationId, DateTimeOffset? from,
            DateTimeOffset? to, int page, int pageSize, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ErrorRecord>>(Records);
    }
}
