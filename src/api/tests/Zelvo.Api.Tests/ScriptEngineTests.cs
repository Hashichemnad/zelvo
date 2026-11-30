using System.Text.Json.Nodes;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Scripts;
using Zelvo.Scripts.Engine;

namespace Zelvo.Api.Tests;

/// <summary>The sandbox of task X1 (decision 1): what a script can and cannot do, without a database.</summary>
public sealed class ScriptEngineTests
{
    private sealed class FakeHost : IScriptHost
    {
        public List<string> Calls { get; } = [];

        public Task<string> ApiAsync(string method, string path, string? bodyJson, string? ifMatch, CancellationToken cancellationToken)
        {
            Calls.Add($"{method} {path} {bodyJson} {ifMatch}");
            return Task.FromResult(new JsonObject { ["status"] = 200, ["ok"] = true, ["etag"] = "\"7\"", ["body"] = new JsonObject { ["path"] = path } }.ToJsonString());
        }

        public async Task<string> HttpAsync(string requestJson, CancellationToken cancellationToken)
        {
            Calls.Add($"http {requestJson}");
            if (requestJson.Contains("slow", StringComparison.Ordinal))
            {
                await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
            }

            if (requestJson.Contains("refused", StringComparison.Ordinal))
            {
                throw new ScriptHostException("host-not-approved", "not approved");
            }

            return """{"status":200,"ok":true,"headers":{},"body":"{\"department\":\"IT\"}"}""";
        }

        public Task<string?> SecretAsync(string name, CancellationToken cancellationToken) => Task.FromResult<string?>(name == "TOKEN" ? "value-1" : null);
    }

    private static ScriptRunResult Run(string code, JsonObject? input = null, ScriptLimits? limits = null, FakeHost? host = null) =>
        ScriptEngine.Run(new ScriptRunRequest { Code = code, Tenant = "t", Token = "x", Input = input ?? [], Limits = limits ?? new ScriptLimits { TimeoutMs = 2_000 } },
            host ?? new FakeHost(), TestContext.Current.CancellationToken);

    [Fact]
    public void A_script_gets_its_input_reaches_the_host_object_and_returns_an_object()
    {
        var host = new FakeHost();
        var result = Run("""
            function run(input) {
              zelvo.log.info('start', input.n);
              console.warn('careful');
              const api = zelvo.api.patch('/incidents/1', { title: 'x' }, { ifMatch: '"3"' });
              const http = zelvo.http.get('https://directory.example.ae/people');
              return { n: input.n + 1, path: api.body.path, etag: api.etag, dept: JSON.parse(http.body).department, secret: zelvo.secrets.get('TOKEN'), none: zelvo.secrets.get('NOPE') };
            }
            """, new JsonObject { ["n"] = 41 }, host: host);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(42, (int)result.Output!["n"]!);
        Assert.Equal("/incidents/1", (string)result.Output["path"]!);
        Assert.Equal("IT", (string)result.Output["dept"]!);
        Assert.Equal("value-1", (string)result.Output["secret"]!);
        Assert.Null(result.Output["none"]);
        Assert.Equal(["info", "warn"], result.Log.Select(l => l.Level));
        Assert.Contains("PATCH /incidents/1 {\"title\":\"x\"} \"3\"", host.Calls);
        Assert.Equal(4, result.HostCalls);
    }

    [Theory]
    [InlineData("function run() { while (true) {} }", "statement-limit")]
    [InlineData("function run() { function f() { return f(); } return f(); }", "recursion-limit")]
    [InlineData("function run() { const a = []; for (;;) a.push('x'.repeat(100000) + a.length); }", "memory-limit")]
    [InlineData("function run() { return eval('1'); }", "script-error")]
    [InlineData("function run() { return new Function('return 1')(); }", "script-error")]
    [InlineData("function run() { leaked = 1; return {}; }", "script-error")]
    [InlineData("function run( {", "syntax-error")]
    [InlineData("function main() { return {}; }", "no-run-function")]
    [InlineData("function run() { return 5; }", "output-not-object")]
    [InlineData("function run() { return { big: 'x'.repeat(300000) }; }", "output-too-large")]
    [InlineData("function run() { zelvo.http.get('https://slow.example.ae/'); }", "timeout")]
    [InlineData("function run() { for (let i = 0; i < 200; i++) zelvo.api.get('/me'); }", "host-call-limit")]
    public void Limits_and_the_sandbox_end_a_run_with_a_code(string code, string expected)
    {
        var result = Run(code, limits: new ScriptLimits { TimeoutMs = 1_000, MaxStatements = 100_000 });
        Assert.False(result.Succeeded);
        Assert.Equal(expected, result.Code);
    }

    [Fact]
    public void Scripts_see_no_clr_timers_modules_or_hidden_natives_and_cannot_change_the_host_object()
    {
        var result = Run("""
            function run() {
              let frozen = false;
              try { zelvo.api = null; } catch (e) { frozen = true; }
              return {
                frozen,
                kinds: [typeof System, typeof importNamespace, typeof setTimeout, typeof require, typeof native, typeof clrHelper].join(','),
              };
            }
            """);
        Assert.True(result.Succeeded, result.Message);
        Assert.True((bool)result.Output!["frozen"]!);
        Assert.Equal("undefined,undefined,undefined,undefined,undefined,undefined", (string)result.Output["kinds"]!);
    }

    [Fact]
    public void Refused_host_calls_throw_errors_with_codes_the_script_can_handle()
    {
        var result = Run("function run() { try { zelvo.http.get('https://refused.example.ae'); } catch (e) { return { code: e.code }; } }");
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("host-not-approved", (string)result.Output!["code"]!);
    }

    [Fact]
    public void Syntax_is_checked_without_running_and_api_paths_stay_below_the_api()
    {
        Assert.Null(ScriptEngine.CheckSyntax("function run(input) { return { a: 1 }; }"));
        Assert.NotNull(ScriptEngine.CheckSyntax("function run( {"));
        Assert.True(ApiScriptHost.IsApiPath("/incidents?page=2"));
        Assert.False(ApiScriptHost.IsApiPath("//evil.example/x"));
        Assert.False(ApiScriptHost.IsApiPath("/../internal"));
        Assert.False(ApiScriptHost.IsApiPath("https://evil.example/"));
        Assert.False(ApiScriptHost.IsApiPath("incidents"));
    }

    [Fact]
    public void Inputs_are_checked_against_the_schema_and_placeholders_are_filled()
    {
        var fields = new List<ScriptField>
        {
            new() { Key = "email", Type = ScriptFieldType.Text, Required = true, Label = new LocalizedText("Email", "البريد") },
            new() { Key = "count", Type = ScriptFieldType.Number },
        };
        Assert.Empty(ScriptDocuments.CheckInput(fields, new JsonObject { ["email"] = "a", ["count"] = 2, ["ticket"] = new JsonObject() }));
        Assert.Equal(3, ScriptDocuments.CheckInput(fields, new JsonObject { ["count"] = "two", ["other"] = 1 }).Count);
        Assert.Equal("INC-000001 for Sara", ScriptDocuments.Fill("{{ticket.number}} for {{ requester.name }}{{unknown.thing}}",
            new Dictionary<string, string?> { ["ticket.number"] = "INC-000001", ["requester.name"] = "Sara" }));
        Assert.NotEmpty(ScriptDocuments.CheckFields([new ScriptField { Key = "1bad" }]));
    }

    [Fact]
    public void Schedules_run_next_in_the_tenant_time_zone()
    {
        var dubai = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai");
        var after = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero); // Monday 14:00 in Dubai
        Assert.Equal(after.AddMinutes(15), ScriptSchedule.Next(new Script { Key = "a", Name = new("A", null), ScheduleKind = ScriptScheduleKind.Minutes, ScheduleEvery = 15 }, dubai, after));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 4, 30, 0, TimeSpan.Zero),
            ScriptSchedule.Next(new Script { Key = "a", Name = new("A", null), ScheduleKind = ScriptScheduleKind.Daily, ScheduleTime = "08:30" }, dubai, after));
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 3, 0, 0, TimeSpan.Zero),
            ScriptSchedule.Next(new Script { Key = "a", Name = new("A", null), ScheduleKind = ScriptScheduleKind.Weekly, ScheduleDay = 5, ScheduleTime = "07:00" }, dubai, after));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 2, 0, 0, TimeSpan.Zero),
            ScriptSchedule.Next(new Script { Key = "a", Name = new("A", null), ScheduleKind = ScriptScheduleKind.Monthly, ScheduleDay = 1, ScheduleTime = "06:00" }, dubai, after));
        Assert.Null(ScriptSchedule.Next(new Script { Key = "a", Name = new("A", null) }, dubai, after));
    }

    [Fact]
    public void Run_tokens_are_random_hashed_and_recognised_by_their_prefix()
    {
        var (prefix, hash, token) = ScriptRunTokens.Create();
        var (other, _, otherToken) = ScriptRunTokens.Create();
        Assert.NotEqual(token, otherToken);
        Assert.NotEqual(prefix, other);
        Assert.Equal(prefix, ScriptRunTokens.PrefixOf(token));
        Assert.Equal(hash, ScriptRunTokens.Hash(token));
        Assert.Null(ScriptRunTokens.PrefixOf("zvk_" + token[4..]));
    }
}
