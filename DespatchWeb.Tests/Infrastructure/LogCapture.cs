using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DespatchWeb.Tests.Infrastructure;

/// <summary>Captures static <c>Log</c> output for the lifetime of the instance; use with <see cref="SerilogGlobalLoggerCollection"/>.</summary>
public sealed class LogCapture : IDisposable, ILogEventSink
{
    private readonly ILogger _previous = Log.Logger;

    public LogCapture() => Log.Logger = new LoggerConfiguration().WriteTo.Sink(this).CreateLogger();

    public List<LogEvent> Events { get; } = [];

    public void Emit(LogEvent logEvent) => Events.Add(logEvent);

    public void Dispose() => Log.Logger = _previous;
}
