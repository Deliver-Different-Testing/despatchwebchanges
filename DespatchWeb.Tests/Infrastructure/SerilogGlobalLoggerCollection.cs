namespace DespatchWeb.Tests.Infrastructure;

/// <summary>
/// Serializes test classes that replace the process-wide Serilog <c>Log.Logger</c> to capture
/// output, so the swap cannot race with other classes running in parallel.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerilogGlobalLoggerCollection
{
    public const string Name = "SerilogGlobalLogger";
}
