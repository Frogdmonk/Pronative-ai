using Microsoft.Extensions.Logging;

namespace Api.Tests;

public sealed class TelemetryTests
{
    // A tiny logger that remembers what was logged, so tests can check the failure is visible.
    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Error)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception));
    }

    [Fact]
    public void RunTool_ReturnsTheToolResult_WhenTheToolSucceeds()
    {
        var logger = new ListLogger();

        var result = Telemetry.RunTool(logger, "Echo", "hello", input => $"echo:{input}");

        Assert.Equal("echo:hello", result);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public void RunTool_ReturnsASafeMessage_WhenTheToolThrows()
    {
        var logger = new ListLogger();

        var result = Telemetry.RunTool(logger, "GetOrderStatus", "ORD-1001",
            _ => throw new InvalidOperationException("secret internal detail"));

        Assert.Contains("GetOrderStatus tool is unavailable", result);
        Assert.Contains("support ticket", result);
        Assert.DoesNotContain("secret internal detail", result); // never leak internals to the customer
    }

    [Fact]
    public void RunTool_LogsTheFullException_WhenTheToolThrows()
    {
        var logger = new ListLogger();
        var failure = new InvalidOperationException("boom");

        Telemetry.RunTool(logger, "SearchPolicy", "returns", _ => throw failure);

        var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Same(failure, error.Error);
    }
}
