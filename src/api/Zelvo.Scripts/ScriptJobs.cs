using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Tickets;
using Zelvo.Tickets.Forms;

namespace Zelvo.Scripts;

/// <summary>
/// Queued runs (scoped; tenant set): the scheduled ones a due schedule makes, and the workflow
/// action "Run a script", whose inputs come from the ticket and whose outputs become an internal
/// note and answers on the ticket's form (task X1).
/// </summary>
public sealed class ScriptRunProcessor(ZelvoDbContext db, ScriptExecutor executor, RestRunner values, TimeProvider time)
{
    /// <summary>Form field types an output may fill.</summary>
    private static readonly FieldType[] FillableTypes = [FieldType.Text, FieldType.Number, FieldType.Date, FieldType.Dropdown, FieldType.Radio, FieldType.Checkbox];

    /// <summary>Queues the scheduled run of script <paramref name="scriptId"/> and works out its next time.</summary>
    public async Task QueueScheduledAsync(Guid scriptId, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.FirstOrDefaultAsync(s => s.Id == scriptId, cancellationToken).ConfigureAwait(false);
        if (script is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        script.LeaseUntil = null;
        if (script is { Active: true, CurrentVersionId: not null } && script.NextRunAt <= now)
        {
            db.ScriptRuns.Add(new ScriptRun
            {
                TenantId = script.TenantId, ScriptId = script.Id, Trigger = ScriptRunTrigger.Schedule, Input = script.ScheduleInput, CreatedAt = now, NextAttemptAt = now,
            });
        }

        var zone = await new Tickets.Reports.ReportBuilder(db).TimeZoneAsync(cancellationToken).ConfigureAwait(false);
        script.NextRunAt = ScriptSchedule.Next(script, zone, now);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs queued run <paramref name="runId"/> if it still waits.</summary>
    public async Task RunQueuedAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.ScriptRuns.FirstOrDefaultAsync(r => r.Id == runId, cancellationToken).ConfigureAwait(false);
        if (run is not { Status: ScriptRunStatus.Queued })
        {
            return;
        }

        var script = await db.Scripts.FirstAsync(s => s.Id == run.ScriptId, cancellationToken).ConfigureAwait(false);
        var version = script.CurrentVersionId is { } versionId
            ? await db.ScriptVersions.FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken).ConfigureAwait(false)
            : null;
        var action = ScriptDocuments.ReadAction(run.Action);
        var ticket = run.TicketId is { } ticketId ? await db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken).ConfigureAwait(false) : null;
        if (!script.Active)
        {
            await executor.RefuseAsync(run, script, version, [], "script-inactive", "The script is switched off.", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (version is null)
        {
            await executor.RefuseAsync(run, script, null, [], "no-approved-version", "The script has no approved version.", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (run.Trigger == ScriptRunTrigger.Workflow && (action is null || ticket is null))
        {
            await executor.RefuseAsync(run, script, version, [], "ticket-gone", "The ticket no longer exists.", cancellationToken).ConfigureAwait(false);
            return;
        }

        var fields = ScriptDocuments.ReadFields(version.Inputs);
        var input = run.Trigger == ScriptRunTrigger.Workflow
            ? await WorkflowInputAsync(fields, action!, ticket!, cancellationToken).ConfigureAwait(false)
            : JsonNode.Parse(run.Input) as JsonObject ?? [];
        if (ScriptDocuments.CheckInput(fields, input) is { Count: > 0 } problems)
        {
            await executor.RefuseAsync(run, script, version, input, "input-invalid", string.Join(' ', problems), cancellationToken).ConfigureAwait(false);
            return;
        }

        var execution = await executor.ExecuteAsync(run, script, version, input, queued: true, cancellationToken).ConfigureAwait(false);
        if (!execution.Retry && execution.Result.Succeeded && run.Trigger == ScriptRunTrigger.Workflow && execution.Result.Output is { } output)
        {
            await ApplyOutputsAsync(script, version, action!, ticket!, output, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The inputs of a workflow run: <c>ticket</c> (id, number, type) and each input's text with placeholders filled.</summary>
    public async Task<JsonObject> WorkflowInputAsync(IReadOnlyList<ScriptField> fields, ScriptActionDocument action, Ticket ticket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(ticket);
        var known = await values.ValuesAsync(Guid.Empty, ticket, cancellationToken).ConfigureAwait(false);
        var input = new JsonObject
        {
            ["ticket"] = new JsonObject { ["id"] = ticket.Id.ToString(), ["number"] = ticket.Number, ["type"] = ticket.Type.ToString() },
        };
        foreach (var field in fields)
        {
            if (action.Inputs.TryGetValue(field.Key, out var template))
            {
                var text = ScriptDocuments.Fill(template, known);
                if (text.Length > 0 || field.Type == ScriptFieldType.Text)
                {
                    input[field.Key] = ScriptDocuments.Typed(field.Type, text);
                }
            }
        }

        return input;
    }

    /// <summary>The outputs as an internal note and as answers on the ticket's form.</summary>
    private async Task ApplyOutputsAsync(Script script, ScriptVersion version, ScriptActionDocument action, Ticket ticket, JsonObject output, CancellationToken cancellationToken)
    {
        var language = await db.TenantSettings.AsNoTracking().Where(s => s.Key == "localization.defaultLanguage").Select(s => s.Value).FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) is "\"ar\"" ? LocalizedText.Arabic : LocalizedText.English;
        var declared = ScriptDocuments.ReadFields(version.Outputs);
        var lines = new List<string>();
        var problems = new List<string>();

        if (action.Fields.Count > 0)
        {
            await FillFormAsync(ticket, action, output, problems, cancellationToken).ConfigureAwait(false);
        }

        if (action.Note)
        {
            var shown = declared.Count > 0 ? declared.Select(d => (d.Key, Label: d.Label.GetOrFallback(language) ?? d.Key)) : output.Select(p => (p.Key, Label: p.Key));
            lines.AddRange(shown.Where(o => output.ContainsKey(o.Key)).Select(o => $"{o.Label}: {ScriptDocuments.Text(output[o.Key]) ?? "—"}"));
        }

        lines.AddRange(problems);
        if (lines.Count == 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (script.SystemUserId is null)
        {
            var account = await SystemAccounts.CreateAsync(db, "script", script.Name.GetOrFallback(language) ?? script.Key, cancellationToken).ConfigureAwait(false);
            script.SystemUserId = account.Id;
        }

        lines.Insert(0, script.Name.GetOrFallback(language) ?? script.Key);
        var body = string.Join('\n', lines);
        db.TicketComments.Add(new TicketComment
        {
            TenantId = ticket.TenantId, TicketId = ticket.Id, Visibility = CommentVisibility.Internal, Body = body.Length <= 20_000 ? body : body[..20_000],
            Language = language, AuthorId = script.SystemUserId.Value, ByStaff = true, CreatedAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fills form answers, each checked by the form engine with the field's own rules; personal-data fields are never filled.</summary>
    private async Task FillFormAsync(Ticket ticket, ScriptActionDocument action, JsonObject output, List<string> problems, CancellationToken cancellationToken)
    {
        var response = await db.TicketFormResponses.FirstOrDefaultAsync(r => r.TicketId == ticket.Id, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            // Rules run on tickets of many forms: one without a form is left as it is.
            return;
        }

        var fields = FormJson.ReadResolved(response.Fields).Select(f => f.Field).ToList();
        var answers = JsonNode.Parse(response.Answers) as JsonObject ?? [];
        var personal = JsonNode.Parse(response.PersonalAnswers) as JsonObject ?? [];
        var changed = false;
        foreach (var (outputKey, fieldKey) in action.Fields)
        {
            var field = fields.FirstOrDefault(f => f.Key == fieldKey);
            if (field is null)
            {
                // This ticket's form has no such field.
                continue;
            }

            if (field.PersonalData || !FillableTypes.Contains(field.Type))
            {
                problems.Add($"{fieldKey}: not a field the script may fill.");
                continue;
            }

            if (output[outputKey] is not { } value)
            {
                continue;
            }

            var candidate = answers.DeepClone().AsObject();
            foreach (var (key, answer) in personal)
            {
                candidate[key] = answer?.DeepClone();
            }

            candidate[fieldKey] = field.Type switch
            {
                FieldType.Number => value is JsonValue n && n.GetValueKind() == JsonValueKind.Number ? n.DeepClone() : ScriptDocuments.Typed(ScriptFieldType.Number, ScriptDocuments.Text(value) ?? string.Empty),
                FieldType.Checkbox => value is JsonValue b && b.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? b.DeepClone() : ScriptDocuments.Typed(ScriptFieldType.Boolean, ScriptDocuments.Text(value) ?? string.Empty),
                _ => JsonValue.Create(ScriptDocuments.Text(value)),
            };
            var checkedAnswers = FormAnswers.Check(fields, candidate, []);
            if (checkedAnswers.Errors.FirstOrDefault(e => e.Field == fieldKey) is { } error)
            {
                problems.Add($"{fieldKey}: {error.Message}");
                continue;
            }

            if (checkedAnswers.Answers[fieldKey] is { } accepted)
            {
                answers[fieldKey] = accepted.DeepClone();
                changed = true;
            }
        }

        if (changed)
        {
            response.Answers = answers.ToJsonString(FormJson.Options);
            response.UpdatedAt = time.GetUtcNow();
        }
    }
}

/// <summary>
/// Worker job (task X1): queues the runs of due schedules and runs queued runs (workflow and
/// scheduled), tenant by tenant, with leases (<c>FOR UPDATE SKIP LOCKED</c>) so several workers
/// share the work; removes runs after <see cref="ScriptOptions.RunRetention"/>.
/// </summary>
public sealed partial class ScriptJob(IServiceScopeFactory scopes, ScriptOptions options, ILogger<ScriptJob> logger) : BackgroundService
{
    private const int BatchSize = 10;
    private DateTimeOffset _nextPurge = DateTimeOffset.MinValue;

    /// <summary>One pass over every tenant with work.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var handled = 0;
        foreach (var (tenantId, slug) in await DueTenantsAsync(cancellationToken).ConfigureAwait(false))
        {
            handled += await RunTenantAsync(tenantId, slug, cancellationToken).ConfigureAwait(false);
        }

        if (DateTimeOffset.UtcNow >= _nextPurge)
        {
            _nextPurge = DateTimeOffset.UtcNow.AddHours(1);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand("SELECT zelvo_purge_script_runs(@before)", (NpgsqlConnection)db.Database.GetDbConnection());
            command.Parameters.AddWithValue("before", DateTimeOffset.UtcNow - options.RunRetention);
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        return handled;
    }

    /// <summary>The due schedules and queued runs of one tenant.</summary>
    public async Task<int> RunTenantAsync(Guid tenantId, string slug, CancellationToken cancellationToken)
    {
        var handled = 0;
        foreach (var id in await ClaimAsync(tenantId, slug, $"""
            UPDATE scripts SET lease_until = {DateTimeOffset.UtcNow + TimeSpan.FromMinutes(2)}
            WHERE id IN (
                SELECT id FROM scripts
                WHERE active AND current_version_id IS NOT NULL AND schedule_kind <> 'None' AND next_run_at <= now()
                  AND (lease_until IS NULL OR lease_until < now())
                ORDER BY next_run_at LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """, cancellationToken).ConfigureAwait(false))
        {
            await InScopeAsync(tenantId, slug, sp => sp.GetRequiredService<ScriptRunProcessor>().QueueScheduledAsync(id, cancellationToken)).ConfigureAwait(false);
        }

        List<Guid> runs;
        do
        {
            runs = await ClaimAsync(tenantId, slug, $"""
                UPDATE script_runs SET lease_until = {DateTimeOffset.UtcNow + TimeSpan.FromMinutes(2)}
                WHERE id IN (
                    SELECT id FROM script_runs
                    WHERE status = 'Queued' AND next_attempt_at <= now() AND (lease_until IS NULL OR lease_until < now())
                    ORDER BY next_attempt_at, id LIMIT {BatchSize}
                    FOR UPDATE SKIP LOCKED)
                RETURNING id AS "Value"
                """, cancellationToken).ConfigureAwait(false);
            foreach (var id in runs)
            {
                await InScopeAsync(tenantId, slug, sp => sp.GetRequiredService<ScriptRunProcessor>().RunQueuedAsync(id, cancellationToken)).ConfigureAwait(false);
                handled++;
            }
        }
        while (runs.Count == BatchSize);

        return handled;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogRunFailed(logger, exception);
            }

            try
            {
                await Task.Delay(options.WorkInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task InScopeAsync(Guid tenantId, string slug, Func<IServiceProvider, Task> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "scripts", "Scripts");
        try
        {
            await work(scope.ServiceProvider).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogItemFailed(logger, slug, exception);
        }
    }

    private async Task<List<Guid>> ClaimAsync(Guid tenantId, string slug, FormattableString sql, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        return await scope.ServiceProvider.GetRequiredService<ZelvoDbContext>().Database.SqlQuery<Guid>(sql).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<(Guid Id, string Slug)>> DueTenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_script_due_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Running scripts failed; trying again shortly.")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A script run of tenant {Tenant} failed; it is tried again.")]
    private static partial void LogItemFailed(ILogger logger, string tenant, Exception exception);
}

/// <summary>Registers scripts for the API and the worker.</summary>
public static class ScriptsServiceCollectionExtensions
{
    /// <summary>What both hosts need: options, the runner client and the executor.</summary>
    public static IServiceCollection AddZelvoScripts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZelvoConnectors(configuration);
        services.TryAddSingleton(_ => ScriptOptions.Read(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => new HttpScriptRunner(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            },
            sp.GetRequiredService<ScriptOptions>()));
        services.TryAddSingleton<IScriptRunner>(sp => sp.GetRequiredService<HttpScriptRunner>());
        services.TryAddScoped<ScriptExecutor>();
        services.TryAddScoped<ScriptRunProcessor>();
        return services;
    }

    /// <summary>The worker side: schedules and queued runs.</summary>
    public static IServiceCollection AddZelvoScriptJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZelvoScripts(configuration);
        services.TryAddSingleton<ScriptJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ScriptJob>());
        return services;
    }
}
