using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zelvo.Scripts.Engine;

/// <summary>The limits of one run (task X1). The API and the worker choose them; the runner never raises them.</summary>
public sealed record ScriptLimits
{
    /// <summary>Default time a run may take, in milliseconds (decision of the Phase 3 plan: 5 s).</summary>
    public const int DefaultTimeoutMs = 5_000;

    /// <summary>Longest time a run may be given (30 s).</summary>
    public const int MaxTimeoutMs = 30_000;

    /// <summary>Memory a run may allocate (32 MB).</summary>
    public const long DefaultMemoryBytes = 32L * 1024 * 1024;

    /// <summary>Statements a run may execute.</summary>
    public const int DefaultMaxStatements = 10_000_000;

    /// <summary>Deepest call stack of a run.</summary>
    public const int DefaultRecursionDepth = 256;

    /// <summary>Largest output, as JSON (256 KB).</summary>
    public const int DefaultOutputBytes = 256 * 1024;

    /// <summary>Most calls to the host object (API, HTTP, secrets) in one run.</summary>
    public const int DefaultMaxHostCalls = 100;

    /// <summary>Most log entries a run keeps.</summary>
    public const int MaxLogEntries = 200;

    /// <summary>Longest log message (longer ones are cut).</summary>
    public const int MaxLogMessageLength = 2_000;

    /// <summary>Longest code a script version may have (200 KB).</summary>
    public const int MaxCodeLength = 200 * 1024;

    /// <summary>Time the run may take.</summary>
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;

    /// <summary>Memory the run may allocate.</summary>
    public long MemoryBytes { get; init; } = DefaultMemoryBytes;

    /// <summary>Statements the run may execute.</summary>
    public int MaxStatements { get; init; } = DefaultMaxStatements;

    /// <summary>Deepest call stack.</summary>
    public int RecursionDepth { get; init; } = DefaultRecursionDepth;

    /// <summary>Largest output in bytes of JSON.</summary>
    public int OutputBytes { get; init; } = DefaultOutputBytes;

    /// <summary>Most host calls.</summary>
    public int MaxHostCalls { get; init; } = DefaultMaxHostCalls;

    /// <summary>The same limits, never above the engine's maximums.</summary>
    public ScriptLimits Clamped() => this with
    {
        TimeoutMs = Math.Clamp(TimeoutMs, 100, MaxTimeoutMs),
        MemoryBytes = Math.Clamp(MemoryBytes, 1L * 1024 * 1024, DefaultMemoryBytes),
        MaxStatements = Math.Clamp(MaxStatements, 1_000, DefaultMaxStatements),
        RecursionDepth = Math.Clamp(RecursionDepth, 16, DefaultRecursionDepth),
        OutputBytes = Math.Clamp(OutputBytes, 1_024, DefaultOutputBytes),
        MaxHostCalls = Math.Clamp(MaxHostCalls, 0, DefaultMaxHostCalls),
    };
}

/// <summary>What the API or the worker asks the runner to run.</summary>
public sealed record ScriptRunRequest
{
    /// <summary>The run's id (for the log only).</summary>
    public Guid RunId { get; init; }

    /// <summary>The script's code: it defines <c>function run(input) { … }</c>.</summary>
    public required string Code { get; init; }

    /// <summary>The run's input, a JSON object.</summary>
    public JsonObject Input { get; init; } = [];

    /// <summary>Limits of the run.</summary>
    public ScriptLimits Limits { get; init; } = new();

    /// <summary>A test run: the API refuses every change made with the run's token.</summary>
    public bool DryRun { get; init; }

    /// <summary>What started the run (Test, Workflow, Schedule, Manual, Action), shown to the script as <c>zelvo.run.trigger</c>.</summary>
    public string Trigger { get; init; } = "Test";

    /// <summary>The tenant the run belongs to (its slug), sent to the API with every call.</summary>
    public required string Tenant { get; init; }

    /// <summary>The run's short-lived token: the script's own integration identity for this run only.</summary>
    public required string Token { get; init; }
}

/// <summary>A log entry written by the script with <c>zelvo.log</c>.</summary>
/// <param name="Level">info, warn or error.</param>
/// <param name="Message">The message (at most <see cref="ScriptLimits.MaxLogMessageLength"/> characters).</param>
/// <param name="AtMs">Milliseconds since the run started.</param>
public sealed record ScriptLogEntry(string Level, string Message, long AtMs);

/// <summary>How a run ended.</summary>
public sealed record ScriptRunResult
{
    /// <summary>Whether the run finished and returned its output.</summary>
    public bool Succeeded { get; init; }

    /// <summary>
    /// Why it failed: <c>timeout</c>, <c>memory-limit</c>, <c>statement-limit</c>, <c>recursion-limit</c>,
    /// <c>output-too-large</c>, <c>output-not-object</c>, <c>host-call-limit</c>, <c>syntax-error</c>,
    /// <c>no-run-function</c>, <c>script-error</c>, <c>runner-busy</c>, <c>runner-unavailable</c> or <c>runner-error</c>.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>The error, for the person who wrote the script.</summary>
    public string? Message { get; init; }

    /// <summary>Line of the error in the code, when known.</summary>
    public int? Line { get; init; }

    /// <summary>What <c>run</c> returned: a JSON object, or null.</summary>
    public JsonObject? Output { get; init; }

    /// <summary>The script's log.</summary>
    public IReadOnlyList<ScriptLogEntry> Log { get; init; } = [];

    /// <summary>How long the run took.</summary>
    public long DurationMs { get; init; }

    /// <summary>Memory allocated by the run, in bytes.</summary>
    public long MemoryBytes { get; init; }

    /// <summary>Calls made to the host object.</summary>
    public int HostCalls { get; init; }

    /// <summary>A failed result.</summary>
    public static ScriptRunResult Failure(string code, string message, long durationMs = 0) =>
        new() { Succeeded = false, Code = code, Message = message, DurationMs = durationMs };
}

/// <summary>JSON settings shared by the runner and its callers.</summary>
public static class ScriptJson
{
    /// <summary>camelCase, as the API.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);
}

/// <summary>The TypeScript definitions of the host object, for authors (embedded <c>zelvo-scripts.d.ts</c>).</summary>
public static class ScriptTypes
{
    /// <summary>The definitions' text.</summary>
    public static async Task<string> ReadAsync()
    {
        await using var stream = typeof(ScriptTypes).Assembly.GetManifestResourceStream("zelvo-scripts.d.ts")
            ?? throw new InvalidOperationException("The script type definitions are missing from the build.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }
}
