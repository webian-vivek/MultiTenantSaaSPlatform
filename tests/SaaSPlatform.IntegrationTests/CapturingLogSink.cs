using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace SaaSPlatform.IntegrationTests;

/// <summary>Keeps every log event in memory.</summary>
public sealed class CapturingLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyCollection<LogEvent> Events => _events;

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    /// <summary>The value of a property as plain text (without the quotes Serilog adds around strings), or null.</summary>
    public static string? Text(LogEvent logEvent, string property) =>
        logEvent.Properties.TryGetValue(property, out var value) ? (value as ScalarValue)?.Value?.ToString() : null;
}
