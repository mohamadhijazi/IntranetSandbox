using System.Collections;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Intranet.Web.Logging;

public sealed class SecretRedactingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly ConsoleLoggerProvider _inner;

    public SecretRedactingLoggerProvider(
        IOptionsMonitor<ConsoleLoggerOptions> options,
        IEnumerable<ConsoleFormatter> formatters)
    {
        _inner = new ConsoleLoggerProvider(options, formatters);
    }

    public ILogger CreateLogger(string categoryName) => new RedactingLogger(_inner.CreateLogger(categoryName));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        if (_inner is ISupportExternalScope scopeAwareProvider)
        {
            scopeAwareProvider.SetScopeProvider(new RedactingScopeProvider(scopeProvider));
        }
    }

    public void Dispose() => _inner.Dispose();

    private sealed class RedactingLogger(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(RedactState(state, static value => value?.ToString() ?? string.Empty));

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var safeState = RedactState(state, value => formatter(state, exception));
            if (exception is not null)
            {
                safeState = safeState.With("ExceptionType", exception.GetType().FullName ?? exception.GetType().Name);
            }

            inner.Log(logLevel, eventId, safeState, null, static (value, _) => value.Message);
        }
    }

    private sealed class RedactingScopeProvider(IExternalScopeProvider inner) : IExternalScopeProvider
    {
        public void ForEachScope<TState>(Action<object, TState> callback, TState state) =>
            inner.ForEachScope((scope, callbackState) => callback(RedactState(scope, static value => value?.ToString() ?? string.Empty), callbackState), state);

        public IDisposable Push(object? state) => inner.Push(RedactState(state, static value => value?.ToString() ?? string.Empty));
    }

    private sealed class RedactedState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly List<KeyValuePair<string, object?>> _values;

        public RedactedState(IEnumerable<KeyValuePair<string, object?>> values, string message)
        {
            _values = values.ToList();
            Message = message;
        }

        public string Message { get; }
        public int Count => _values.Count;
        public KeyValuePair<string, object?> this[int index] => _values[index];
        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public override string ToString() => Message;

        public RedactedState With(string key, object? value)
        {
            var values = _values.Where(pair => pair.Key != key).Append(new KeyValuePair<string, object?>(key, value));
            return new RedactedState(values, Message);
        }
    }

    private static RedactedState RedactState<TState>(TState state, Func<TState, string> format)
    {
        var message = RedactText(format(state));
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            var pairs = values.ToList();
            foreach (var pair in pairs.Where(pair => IsSensitiveKey(pair.Key)))
            {
                var secret = pair.Value?.ToString();
                if (!string.IsNullOrEmpty(secret))
                {
                    message = message.Replace(secret, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
                }
            }

            var safeValues = pairs.Select(pair => new KeyValuePair<string, object?>(
                pair.Key,
                IsSensitiveKey(pair.Key) ? "[REDACTED]" : RedactValue(pair.Value)));
            return new RedactedState(safeValues, message);
        }

        return new RedactedState([new KeyValuePair<string, object?>("{OriginalFormat}", message)], message);
    }

    private static object? RedactValue(object? value) => value is string text ? RedactText(text) : value;

    private static bool IsSensitiveKey(string key) => Regex.IsMatch(
        key,
        @"(?i)(secret|password|passwd|token|api[_-]?key|connectionstring|authorization)",
        RegexOptions.CultureInvariant);

    private static string RedactText(string value)
    {
        var redacted = Regex.Replace(value, @"(?i)\b(password|passwd|secret|token|api[_-]?key|connectionstring|authorization)\b\s*[:=]\s*[^;\s,]+", "$1=[REDACTED]");
        redacted = Regex.Replace(redacted, @"(?i)\bBearer\s+[^\s,;]+", "Bearer [REDACTED]");
        return Regex.Replace(redacted, @"(?is)\b(SELECT|INSERT\s+INTO|UPDATE\s+|DELETE\s+FROM|CREATE\s+|ALTER\s+|DROP\s+).*", "[SQL REDACTED]");
    }
}
