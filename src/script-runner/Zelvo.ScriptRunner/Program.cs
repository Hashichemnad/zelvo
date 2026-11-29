using System.Security.Cryptography;
using System.Text;
using Zelvo.Licensing;
using Zelvo.Observability;
using Zelvo.ScriptRunner;
using Zelvo.Scripts.Engine;

// Zelvo's script-runner service (module 28, task X1; decision 1 of the Phase 3 plan). It runs one
// script per request in a fresh Jint engine with the limits the caller gives (never above the
// engine's maximums) and answers the run's result. Only the API and the worker call it, with the
// shared token ZELVO_SCRIPT_RUNNER_TOKEN; it calls only the API, at ScriptRunner:ApiUrl, with each
// run's own short-lived token. See docs/architecture/scripts.md.
var builder = WebApplication.CreateBuilder(args);
builder.AddZelvoTelemetry("zelvo-script-runner");
// A modified component refuses to start in release builds (task F6). The runner has no database
// connection, so it only checks itself and logs the result.
builder.Services.AddZelvoReleaseIntegrity("script-runner");
builder.Services.AddSingleton(_ => RunnerOptions.Read(builder.Configuration));
builder.Services.AddSingleton<ScriptRunnerService>();
builder.Services.AddHttpClient(ScriptRunnerService.ApiClientName, (sp, client) =>
    {
        client.BaseAddress = sp.GetRequiredService<RunnerOptions>().ApiUrl;
        client.Timeout = TimeSpan.FromMilliseconds(ScriptLimits.MaxTimeoutMs + 5_000);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

var app = builder.Build();
var options = app.Services.GetRequiredService<RunnerOptions>();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
app.MapPost("/run", async (HttpContext context, ScriptRunRequest request, ScriptRunnerService runner) =>
{
    if (!Authorised(context, options.Token))
    {
        return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized", extensions: new Dictionary<string, object?> { ["code"] = "runner-unauthorized" });
    }

    var result = await runner.RunAsync(request, context.RequestAborted).ConfigureAwait(false);
    return result.Code == "runner-busy" ? Results.Json(result, ScriptJson.Options, statusCode: StatusCodes.Status503ServiceUnavailable) : Results.Json(result, ScriptJson.Options);
});

await app.RunAsync().ConfigureAwait(false);

static bool Authorised(HttpContext context, string token)
{
    var header = context.Request.Headers.Authorization.ToString();
    const string prefix = "Bearer ";
    if (!header.StartsWith(prefix, StringComparison.Ordinal))
    {
        return false;
    }

    var sent = Encoding.UTF8.GetBytes(header[prefix.Length..]);
    var expected = Encoding.UTF8.GetBytes(token);
    return sent.Length == expected.Length && CryptographicOperations.FixedTimeEquals(sent, expected);
}
