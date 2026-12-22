using System.Diagnostics;

namespace Api;

// One ActivitySource for the whole app. Every span we create comes from here.
// The name is how Program.cs tells OpenTelemetry "listen to this source".
public static class Telemetry
{
    public const string SourceName = "SupportAgent";

    public static readonly ActivitySource Source = new(SourceName);

    // OpenInference attribute names, so AI trace tools (Langfuse) can read the spans.
    public const string SpanKind = "openinference.span.kind";
    public const string ToolName = "tool.name";
    public const string InputValue = "input.value";
    public const string OutputValue = "output.value";
}
