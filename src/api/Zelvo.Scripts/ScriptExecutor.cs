using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Integrations;
using Zelvo.Scripts.Engine;
using Zelvo.Tickets;

namespace Zelvo.Scripts;

/// <summary>The result of <see cref="ScriptExecutor.ExecuteAsync"/>.</summary>
/// <param name="Result">How the run ended (unmasked, for the caller only).</param>
/// <param name="Retry">The run went back to the queue (the runner was busy or unreachable, or the tenant's limit was reached).</param>
public sealed record ScriptExecution(ScriptRunResult Result, bool Retry);

/// <summary>
/// Runs one <see cref="ScriptRun"/> (scoped; tenant set): the tenant's runs-per-minute limit, a new
/// short-lived token, the call to the runner, and the record of the run with its input, output and
/// log masked (task X1). Every run is in the audit log as <c>scripts.run</c>.
/// </summary>
public sealed class ScriptExecutor(ZelvoDbContext db, IScriptRunner runner, IAuditLog audit, ITenantContext tenant, ScriptOptions options, TimeProvider time)
{
    /// <summary>Margin after the run's time limit during which its token still works.</summary>
    public static readonly TimeSpan TokenMargin = TimeSpan.FromSeconds(15);

    /// <summary>The tenant's script settings.</summary>
    public Task<ScriptSettingsValue> SettingsAsync(CancellationToken cancellationToken) =>
        TicketSettingKeys.ReadAsync(db, ScriptSettingsValue.Key, ScriptSettingsValue.Default, s => s.IsValid(), cancellationToken);

    /// <summary>
    /// Runs <paramref name="run"/> (tracked) with <paramref name="version"/> of <paramref name="script"/>.
    /// With <paramref name="queued"/>, a busy or unreachable runner or the tenant's limit puts it back
    /// in the queue; otherwise those end the run as failed.
    /// </summary>
    public async Task<ScriptExecution> ExecuteAsync(ScriptRun run, Script script, ScriptVersion version, JsonObject input, bool queued, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(input);
        var now = time.GetUtcNow();
        var settings = await SettingsAsync(cancellationToken).ConfigureAwait(false);
        var started = await db.ScriptRuns.CountAsync(r => r.StartedAt > now.AddMinutes(-1) && r.Id != run.Id, cancellationToken).ConfigureAwait(false);
        if (started >= settings.RunsPerMinute)
        {
            var limited = ScriptRunResult.Failure("rate-limited", $"The organisation's scripts may start {settings.RunsPerMinute} runs a minute.");
            if (queued)
            {
                run.NextAttemptAt = now.AddMinutes(1);
                run.LeaseUntil = null;
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return new ScriptExecution(limited, true);
            }

            await RecordAsync(run, script, version, input, limited, cancellationToken).ConfigureAwait(false);
            return new ScriptExecution(limited, false);
        }

        var (prefix, hash, token) = ScriptRunTokens.Create();
        run.VersionId = version.Id;
        run.Status = ScriptRunStatus.Running;
        run.StartedAt = now;
        run.Attempts++;
        run.TokenPrefix = prefix;
        run.TokenHash = hash;
        run.TokenExpiresAt = now.AddSeconds(version.TimeoutSeconds) + TokenMargin;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var result = await runner.RunAsync(new ScriptRunRequest
        {
            RunId = run.Id,
            Code = version.Code,
            Input = input,
            Limits = new ScriptLimits { TimeoutMs = version.TimeoutSeconds * 1000 },
            DryRun = run.DryRun,
            Trigger = run.Trigger.ToString(),
            Tenant = tenant.Slug ?? throw new InvalidOperationException("A script run needs a tenant."),
            Token = token,
        }, cancellationToken).ConfigureAwait(false);

        if (queued && result.Code is "runner-busy" or "runner-unavailable" && run.Attempts <= options.RetryDelays.Count)
        {
            run.Status = ScriptRunStatus.Queued;
            run.StartedAt = null;
            run.TokenPrefix = null;
            run.TokenHash = null;
            run.TokenExpiresAt = null;
            run.NextAttemptAt = time.GetUtcNow() + options.RetryDelays[run.Attempts - 1];
            run.LeaseUntil = null;
            run.Code = result.Code;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new ScriptExecution(result, true);
        }

        await RecordAsync(run, script, version, input, result, cancellationToken).ConfigureAwait(false);
        return new ScriptExecution(result, false);
    }

    /// <summary>Ends <paramref name="run"/> without running it (inactive script, no approved version, bad input).</summary>
    public Task RefuseAsync(ScriptRun run, Script script, ScriptVersion? version, JsonObject input, string code, string message, CancellationToken cancellationToken) =>
        RecordAsync(run, script, version, input, ScriptRunResult.Failure(code, message), cancellationToken);

    private async Task RecordAsync(ScriptRun run, Script script, ScriptVersion? version, JsonObject input, ScriptRunResult result, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        run.VersionId ??= version?.Id;
        run.Status = result.Succeeded ? ScriptRunStatus.Succeeded : ScriptRunStatus.Failed;
        run.Code = result.Code;
        run.Error = result.Message is null ? null : Shorten(PersonalDataMasker.MaskText(result.Line is { } line ? $"{result.Message} (line {line})" : result.Message), ScriptRun.ErrorMaxLength);
        run.Input = Masked(input) ?? "{}";
        run.Output = Masked(result.Output);
        run.Log = JsonSerializer.Serialize(result.Log.Select(l => new ScriptLogEntry(l.Level, PersonalDataMasker.MaskText(l.Message), l.AtMs)), ScriptJson.Options);
        run.DurationMs = result.DurationMs;
        run.MemoryBytes = result.MemoryBytes;
        run.HostCalls = result.HostCalls;
        run.StartedAt ??= now;
        run.FinishedAt = now;
        run.NextAttemptAt = null;
        run.LeaseUntil = null;
        // The token stops working at once.
        run.TokenPrefix = null;
        run.TokenHash = null;
        run.TokenExpiresAt = null;
        if (!run.DryRun)
        {
            script.LastRunAt = now;
        }

        audit.Add(AuditCategory.Admin, "scripts.run", "script", script.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["runId"] = run.Id.ToString(),
            ["versionId"] = run.VersionId?.ToString(),
            ["trigger"] = run.Trigger.ToString(),
            ["dryRun"] = run.DryRun,
            ["outcome"] = run.Status.ToString(),
            ["code"] = result.Code,
            ["durationMs"] = result.DurationMs,
            ["ticketId"] = run.TicketId?.ToString(),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string? Masked(JsonNode? node) => node is null ? null : PersonalDataMasker.MaskNode(node.DeepClone())?.ToJsonString(ScriptJson.Options);

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>When a script's schedule runs next (tenant time zone; task X1).</summary>
public static class ScriptSchedule
{
    /// <summary>The first run strictly after <paramref name="after"/>, or null without a schedule.</summary>
    public static DateTimeOffset? Next(Script script, TimeZoneInfo zone, DateTimeOffset after)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(zone);
        if (script.ScheduleKind == ScriptScheduleKind.Minutes)
        {
            return script.ScheduleEvery is { } every ? after.AddMinutes(every) : null;
        }

        if (script.ScheduleKind == ScriptScheduleKind.None
            || !TimeOnly.TryParseExact(script.ScheduleTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTime(after, zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        for (var i = 0; i < 400; i++, date = date.AddDays(1))
        {
            var fits = script.ScheduleKind switch
            {
                ScriptScheduleKind.Daily => true,
                ScriptScheduleKind.Weekly => ((int)date.DayOfWeek + 6) % 7 + 1 == script.ScheduleDay,
                ScriptScheduleKind.Monthly => date.Day == script.ScheduleDay,
                _ => false,
            };
            if (!fits)
            {
                continue;
            }

            var wall = date.ToDateTime(at);
            if (zone.IsInvalidTime(wall))
            {
                wall = wall.AddHours(1);
            }

            var candidate = new DateTimeOffset(wall, zone.GetUtcOffset(wall));
            if (candidate > after)
            {
                return candidate.ToUniversalTime();
            }
        }

        return null;
    }
}
