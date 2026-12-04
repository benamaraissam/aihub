using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Keeps the app's log events (Serilog reads sinks from DI) so tests can check diagnostics.</summary>
public sealed class LogSink : ILogEventSink
{
    private static readonly MessageTemplateTextFormatter Literal = new("{Message:l}", System.Globalization.CultureInfo.InvariantCulture);
    private readonly ConcurrentQueue<(string Category, LogEventLevel Level, string Message)> _events = new();

    public IReadOnlyList<(string Category, LogEventLevel Level, string Message)> Events => [.. _events];

    public IEnumerable<string> Messages => _events.Select(e => e.Message);

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        var category = logEvent.Properties.TryGetValue("SourceContext", out var c) ? c.ToString().Trim('"') : string.Empty;
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        Literal.Format(logEvent, text);
        _events.Enqueue((category, logEvent.Level, text.ToString()));
    }
}
