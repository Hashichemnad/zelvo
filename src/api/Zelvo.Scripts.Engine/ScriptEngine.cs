using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Zelvo.Scripts.Engine;

/// <summary>
/// Runs one script (task X1, decision 1): JavaScript (ECMAScript 2023, strict mode, no modules)
/// interpreted by Jint. The script defines <c>function run(input)</c> and returns an object.
/// </summary>
/// <remarks>
/// What the sandbox allows: the language's own built-ins and the frozen <c>zelvo</c> host object
/// (and <c>console</c>, which writes to <c>zelvo.log</c>). Not allowed: any .NET type or reflection
/// (no CLR interop is enabled and every host function takes and returns JSON text only),
/// <c>eval</c> and <c>new Function</c> (string compilation disabled), timers, modules, the file system
/// and the network (the runner's container has none but the API). Each run gets a fresh engine with
/// limits on time (also covering host calls), allocated memory, statements, recursion, output size
/// and the number of host calls.
/// </remarks>
public static class ScriptEngine
{
    // Runs before the script and closes over the native function, which the script never sees.
    private const string Bootstrap = """
        (function (native, runInfo) {
          'use strict';
          const freeze = Object.freeze;
          const call = (kind, a, b, c, d) => {
            const r = JSON.parse(native(kind, a, b, c, d));
            if (r && r.error) {
              const e = new Error(r.error.message);
              e.code = r.error.code;
              throw e;
            }
            return r;
          };
          const text = (v) => v === undefined || v === null ? undefined : (typeof v === 'string' ? v : JSON.stringify(v));
          const api = (method, path, data, options) =>
            call('api', method, String(path), data === undefined ? undefined : JSON.stringify(data),
              options && options.ifMatch !== undefined && options.ifMatch !== null ? String(options.ifMatch) : undefined);
          const http = (request) => {
            if (!request || typeof request !== 'object') throw new TypeError('zelvo.http.request needs { method, url, headers, body }.');
            return call('http', JSON.stringify({
              method: String(request.method || 'GET'), url: String(request.url),
              headers: request.headers || {}, body: text(request.body),
            }));
          };
          const log = (level) => (...parts) => {
            native('log', level, parts.map((p) => typeof p === 'string' ? p : JSON.stringify(p)).join(' '));
          };
          const info = JSON.parse(runInfo);
          const zelvo = freeze({
            api: freeze({
              get: (path, options) => api('GET', path, undefined, options),
              post: (path, data, options) => api('POST', path, data, options),
              put: (path, data, options) => api('PUT', path, data, options),
              patch: (path, data, options) => api('PATCH', path, data, options),
              delete: (path, options) => api('DELETE', path, undefined, options),
            }),
            http: freeze({
              request: http,
              get: (url, headers) => http({ method: 'GET', url, headers }),
              post: (url, body, headers) => http({ method: 'POST', url, headers, body }),
              put: (url, body, headers) => http({ method: 'PUT', url, headers, body }),
              patch: (url, body, headers) => http({ method: 'PATCH', url, headers, body }),
              delete: (url, headers) => http({ method: 'DELETE', url, headers }),
            }),
            secrets: freeze({ get: (name) => call('secret', String(name)).value }),
            log: freeze({ info: log('info'), warn: log('warn'), error: log('error') }),
            run: freeze({ id: info.id, dryRun: info.dryRun, trigger: info.trigger }),
          });
          const console = freeze({ log: log('info'), info: log('info'), warn: log('warn'), error: log('error') });
          return freeze({
            zelvo, console,
            main: (fn, input) => fn(JSON.parse(input)),
            out: (value) => JSON.stringify(value === undefined ? null : value),
          });
        })
        """;

    /// <summary>The first syntax problem of <paramref name="code"/> (message and line), or null when it parses.</summary>
    public static (string Message, int? Line)? CheckSyntax(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        try
        {
            Jint.Engine.PrepareScript(code, options: new ScriptPreparationOptions { ParsingOptions = new ScriptParsingOptions { Tolerant = false } });
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var line = exception is JavaScriptException js ? Line(js) : LineOf(exception.Message);
            return (Short(exception.Message), line);
        }
    }

    private static int? LineOf(string message)
    {
        var match = System.Text.RegularExpressions.Regex.Match(message, @":(\d+):\d+\)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50));
        return match.Success && int.TryParse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var line) ? line : null;
    }

    /// <summary>Runs <paramref name="request"/> with <paramref name="host"/> behind the <c>zelvo</c> object.</summary>
    public static ScriptRunResult Run(ScriptRunRequest request, IScriptHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (request.Code.Length > ScriptLimits.MaxCodeLength)
        {
            return ScriptRunResult.Failure("code-too-large", $"The code is longer than {ScriptLimits.MaxCodeLength / 1024} KB.");
        }

        var limits = request.Limits.Clamped();
        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limits.TimeoutMs);
        var state = new RunState(host, limits, watch, deadline.Token, cancellationToken);
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        try
        {
            using var engine = new Jint.Engine(options => options
                .Strict()
                .DisableStringCompilation()
                .TimeoutInterval(TimeSpan.FromMilliseconds(limits.TimeoutMs))
                .LimitMemory(limits.MemoryBytes)
                .MaxStatements(limits.MaxStatements)
                .LimitRecursion(limits.RecursionDepth)
                .CancellationToken(deadline.Token));

            var native = new ClrFunction(engine, "native", (_, args) => state.Call(args), 5);
            var runInfo = JsonSerializer.Serialize(new { id = request.RunId, dryRun = request.DryRun, trigger = request.Trigger }, ScriptJson.Options);
            var sandbox = engine.Evaluate(Bootstrap).Call(native, runInfo).AsObject();
            engine.SetValue("zelvo", sandbox.Get("zelvo"));
            engine.SetValue("console", sandbox.Get("console"));

            engine.Execute(request.Code);
            var run = engine.GetValue("run");
            if (!run.IsCallable())
            {
                return Finish(state, ScriptRunResult.Failure("no-run-function", "The script must define function run(input)."), allocatedBefore);
            }

            var input = request.Input.ToJsonString(ScriptJson.Options);
            var value = sandbox.Get("main").Call(run, input).UnwrapIfPromise(TimeSpan.FromMilliseconds(limits.TimeoutMs));
            var json = sandbox.Get("out").Call(value).AsString();
            if (Encoding.UTF8.GetByteCount(json) > limits.OutputBytes)
            {
                return Finish(state, ScriptRunResult.Failure("output-too-large", $"The output is larger than {limits.OutputBytes / 1024} KB."), allocatedBefore);
            }

            var output = JsonNode.Parse(json);
            if (output is not null and not JsonObject)
            {
                return Finish(state, ScriptRunResult.Failure("output-not-object", "run(input) must return an object (or nothing)."), allocatedBefore);
            }

            return Finish(state, new ScriptRunResult { Succeeded = true, Output = output as JsonObject }, allocatedBefore);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Finish(state, Classify(exception, deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested), allocatedBefore);
        }
    }

    private static ScriptRunResult Finish(RunState state, ScriptRunResult result, long allocatedBefore) => result with
    {
        Log = state.Log,
        DurationMs = state.Watch.ElapsedMilliseconds,
        MemoryBytes = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore),
        HostCalls = state.HostCalls,
    };

    private static ScriptRunResult Classify(Exception exception, bool deadlinePassed)
    {
        // Unwraps what Jint or the host wrapped.
        var inner = exception;
        while (inner is not JavaScriptException && inner.InnerException is { } next && inner is not ScriptLimitException)
        {
            inner = next;
        }

        return inner switch
        {
            ScriptLimitException limit => ScriptRunResult.Failure(limit.Code, limit.Message),
            TimeoutException => ScriptRunResult.Failure("timeout", "The script took longer than its time limit."),
            MemoryLimitExceededException => ScriptRunResult.Failure("memory-limit", "The script used more memory than its limit."),
            StatementsCountOverflowException => ScriptRunResult.Failure("statement-limit", "The script ran more statements than its limit."),
            RecursionDepthOverflowException => ScriptRunResult.Failure("recursion-limit", "The script's calls nested deeper than its limit."),
            ExecutionCanceledException or OperationCanceledException when deadlinePassed => ScriptRunResult.Failure("timeout", "The script took longer than its time limit."),
            ExecutionCanceledException or OperationCanceledException => ScriptRunResult.Failure("cancelled", "The run was stopped."),
            JavaScriptException js when IsSyntaxError(js) => ScriptRunResult.Failure("syntax-error", Short(js.Message)) with { Line = Line(js) },
            // Task R1: a dry run that reached a change it may not make is told apart from a broken script.
            JavaScriptException js when CodeOf(js) == "script-dry-run" => ScriptRunResult.Failure("script-dry-run", Short(js.Message)) with { Line = Line(js) },
            JavaScriptException js => ScriptRunResult.Failure("script-error", Short(js.Message)) with { Line = Line(js) },
            _ when inner.GetType().Name.Contains("Parse", StringComparison.Ordinal) => ScriptRunResult.Failure("syntax-error", Short(inner.Message)),
            _ => ScriptRunResult.Failure("script-error", Short(inner.Message)),
        };
    }

    private static string? CodeOf(JavaScriptException exception) =>
        exception.Error is ObjectInstance error && error.Get("code") is JsString code ? code.ToString() : null;

    private static bool IsSyntaxError(JavaScriptException exception) =>
        exception.Error is ObjectInstance error && error.Get("name") is JsString name && name.ToString() == "SyntaxError";

    private static int? Line(JavaScriptException exception) => exception.Location.Start.Line is > 0 and var line ? line : null;

    private static string Short(string message) => message.Length <= 1_000 ? message : message[..1_000];

    /// <summary>A limit of the host object was reached.</summary>
    private sealed class ScriptLimitException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }

    /// <summary>The run's log, counters and the host calls behind the native function.</summary>
    private sealed class RunState(IScriptHost host, ScriptLimits limits, Stopwatch watch, CancellationToken deadline, CancellationToken stopped)
    {
        private readonly List<ScriptLogEntry> _log = [];

        public Stopwatch Watch { get; } = watch;

        public IReadOnlyList<ScriptLogEntry> Log => _log;

        public int HostCalls { get; private set; }

        public JsValue Call(JsValue[] args)
        {
            var kind = Arg(args, 0);
            if (kind == "log")
            {
                if (_log.Count < ScriptLimits.MaxLogEntries)
                {
                    var message = Arg(args, 2) ?? string.Empty;
                    _log.Add(new ScriptLogEntry(Arg(args, 1) ?? "info", message.Length <= ScriptLimits.MaxLogMessageLength ? message : message[..ScriptLimits.MaxLogMessageLength],
                        Watch.ElapsedMilliseconds));
                }

                return JsValue.Undefined;
            }

            if (++HostCalls > limits.MaxHostCalls)
            {
                throw new ScriptLimitException("host-call-limit", $"The script made more than {limits.MaxHostCalls} calls to zelvo.api, zelvo.http and zelvo.secrets.");
            }

            try
            {
                var answer = kind switch
                {
                    "api" => host.ApiAsync(Arg(args, 1) ?? "GET", Arg(args, 2) ?? "/", Arg(args, 3), Arg(args, 4), deadline).GetAwaiter().GetResult(),
                    "http" => host.HttpAsync(Arg(args, 1) ?? "{}", deadline).GetAwaiter().GetResult(),
                    "secret" => JsonSerializer.Serialize(new { value = host.SecretAsync(Arg(args, 1) ?? string.Empty, deadline).GetAwaiter().GetResult() }, ScriptJson.Options),
                    _ => Error("unknown-call", "Unknown host call."),
                };
                return new JsString(answer);
            }
            catch (ScriptHostException refused)
            {
                return new JsString(Error(refused.Code, refused.Message));
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !stopped.IsCancellationRequested)
            {
                throw new TimeoutException("The script took longer than its time limit.");
            }
            catch (HttpRequestException failed)
            {
                return new JsString(Error("host-unavailable", failed.Message));
            }
        }

        private static string? Arg(JsValue[] args, int index) => args.Length > index && args[index] is JsString s ? s.ToString() : null;

        private static string Error(string code, string message) =>
            JsonSerializer.Serialize(new { error = new { code, message } }, ScriptJson.Options);
    }
}
