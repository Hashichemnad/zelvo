using Zelvo.Scripts.Engine;

namespace Zelvo.ScriptRunner;

/// <summary>The runner's settings.</summary>
internal sealed class RunnerOptions
{
    /// <summary>Shortest shared token accepted.</summary>
    public const int MinTokenLength = 32;

    /// <summary>The API's internal address (the only address the container can reach).</summary>
    public required Uri ApiUrl { get; init; }

    /// <summary>The shared token the API and the worker send (<c>ZELVO_SCRIPT_RUNNER_TOKEN</c>).</summary>
    public required string Token { get; init; }

    /// <summary>Runs at the same time; more are refused with <c>runner-busy</c> and tried again by the caller.</summary>
    public int MaxConcurrentRuns { get; init; } = 4;

    public static RunnerOptions Read(IConfiguration configuration)
    {
        var token = configuration["ScriptRunner:Token"];
        if (token is not { Length: >= MinTokenLength })
        {
            throw new InvalidOperationException($"ScriptRunner:Token (ZELVO_SCRIPT_RUNNER_TOKEN) must be set to at least {MinTokenLength} characters.");
        }

        var url = configuration["ScriptRunner:ApiUrl"] is { Length: > 0 } value ? value : "http://api:8080/";
        return new RunnerOptions
        {
            ApiUrl = new Uri(url.EndsWith('/') ? url : url + "/", UriKind.Absolute),
            Token = token,
            MaxConcurrentRuns = Math.Clamp(configuration.GetValue("ScriptRunner:MaxConcurrentRuns", 4), 1, 64),
        };
    }
}

/// <summary>Runs scripts, a few at a time, each on its own thread with its own engine.</summary>
internal sealed partial class ScriptRunnerService(RunnerOptions options, IHttpClientFactory clients, ILogger<ScriptRunnerService> logger) : IDisposable
{
    public const string ApiClientName = "zelvo-api";

    private readonly SemaphoreSlim _slots = new(options.MaxConcurrentRuns, options.MaxConcurrentRuns);

    public void Dispose() => _slots.Dispose();

    public async Task<ScriptRunResult> RunAsync(ScriptRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await _slots.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
        {
            return ScriptRunResult.Failure("runner-busy", "The script runner is busy; the run is tried again.");
        }

        try
        {
            var host = new ApiScriptHost(clients.CreateClient(ApiClientName), request.Tenant, request.Token);
            // Each run on a thread of its own, so a long interpretation never holds the request pool.
            var result = await Task.Factory.StartNew(() => ScriptEngine.Run(request, host, cancellationToken), cancellationToken,
                TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            LogRun(logger, request.RunId, result.Succeeded, result.Code ?? "ok", result.DurationMs);
            return result;
        }
        finally
        {
            _slots.Release();
        }
    }

    // Never logs the code, input, output or the script's log: they can hold personal data.
    [LoggerMessage(Level = LogLevel.Information, Message = "Script run {RunId} finished: succeeded {Succeeded}, {Code}, {DurationMs} ms")]
    private static partial void LogRun(ILogger logger, Guid runId, bool succeeded, string code, long durationMs);
}
