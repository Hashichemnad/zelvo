using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Events;

/// <summary>What one tenant's event job run did (task N2: maintenance windows are looked at every run).</summary>
internal sealed record EventJobRun(int EmailsProcessed, int AlertsRemoved, int GroupsRemoved);

/// <summary>
/// The event job (module 22, task N1), in the API every <c>Events:Jobs:Interval</c> (10 seconds)
/// for the tenants with work (<c>zelvo_event_job_tenants()</c>), under an advisory lock per tenant:
/// alerts the worker read from Alerts mailboxes go through the event engine, and once an hour
/// cleared alerts older than 90 days are removed, except those whose group has an incident.
/// </summary>
internal sealed partial class EventJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<EventJobs> logger, TimeProvider time) : BackgroundService
{
    /// <summary>How long cleared alerts are kept.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    private DateTimeOffset _lastCleanUp = DateTimeOffset.MinValue;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Events:Jobs:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = time.GetUtcNow();
                var cleanUp = now - _lastCleanUp >= TimeSpan.FromHours(1);
                foreach (var (id, slug) in await TenantsAsync(stoppingToken))
                {
                    await RunTenantAsync(id, slug, now, cleanUp, stoppingToken);
                }

                if (cleanUp)
                {
                    _lastCleanUp = now;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(configuration.GetValue("Events:Jobs:Interval", TimeSpan.FromSeconds(10)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests call it); null when another instance holds the lock.</summary>
    public async Task<EventJobRun?> RunTenantAsync(Guid tenantId, string slug, DateTimeOffset now, bool cleanUp, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "events.job", "Event management");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.event-job'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                var emails = await InboxAsync(scope.ServiceProvider, db, cancellationToken);
                var (alerts, groups) = cleanUp ? await CleanUpAsync(db, now, cancellationToken) : (0, 0);
                await AfterAsync(scope.ServiceProvider, now, cancellationToken);
                return new EventJobRun(emails, alerts, groups);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.event-job'), hashtext(@tenant))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Task N2: suppressed alerts whose maintenance window ended meet the event rules.</summary>
    private static async Task AfterAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (services.GetService<Zelvo.Licensing.ILicenseService>()?.IsModuleLicensed(Zelvo.Licensing.LicensedModules.EventManagement) == false)
        {
            return;
        }

        await services.GetRequiredService<EventEngine>().ReleaseEndedAsync(cancellationToken);
    }

    private static async Task<int> InboxAsync(IServiceProvider services, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        // Email alerts need module 22; without it they wait.
        if (services.GetService<Zelvo.Licensing.ILicenseService>()?.IsModuleLicensed(Zelvo.Licensing.LicensedModules.EventManagement) == false)
        {
            return 0;
        }

        var entries = await db.AlertInbox.Where(e => e.ProcessedAt == null && e.Attempts < 5).OrderBy(e => e.Id).Take(100).ToListAsync(cancellationToken);
        var done = 0;
        foreach (var entry in entries)
        {
            var source = await db.MonitoringSources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == entry.SourceId, cancellationToken);
            try
            {
                var alerts = JsonSerializer.Deserialize<List<IncomingAlert>>(entry.Alerts, AlertMapping.JsonOptions) ?? [];
                if (source is { Active: true })
                {
                    await services.GetRequiredService<EventEngine>().ProcessAsync(source, alerts, cancellationToken);
                }

                entry.ProcessedAt = DateTimeOffset.UtcNow;
                done++;
            }
            catch (Exception exception) when (exception is JsonException or DbUpdateException or InvalidOperationException)
            {
                db.ChangeTracker.Clear();
                db.AlertInbox.Attach(entry);
                entry.Attempts++;
                entry.Error = exception.GetType().Name;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return done;
    }

    private static async Task<(int Alerts, int Groups)> CleanUpAsync(ZelvoDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = now - Retention;
        // Alerts of groups with an incident are kept with the incident's history.
        var alerts = await db.MonitoringAlerts
            .Where(a => a.State == AlertState.Cleared && a.ClearedAt < before && a.TicketId == null
                && (a.GroupId == null || !db.AlertGroups.Any(g => g.Id == a.GroupId && g.TicketId != null)))
            .ExecuteDeleteAsync(cancellationToken);
        var groups = await db.AlertGroups
            .Where(g => g.State == AlertGroupState.Cleared && g.ClearedAt < before && g.TicketId == null && !db.MonitoringAlerts.Any(a => a.GroupId == g.Id))
            .ExecuteDeleteAsync(cancellationToken);
        await db.AlertInbox.Where(e => e.ReceivedAt < before).ExecuteDeleteAsync(cancellationToken);
        return (alerts, groups);
    }

    private static async Task<bool> LockAsync(ZelvoDbContext db, Guid tenantId, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private async Task<List<(Guid Id, string Slug)>> TenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_event_job_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The event job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>Registers event management (module 22, task N1) in the API.</summary>
internal static class EventSetup
{
    public static IServiceCollection AddZelvoEvents(this IServiceCollection services)
    {
        services.AddScoped<EventEngine>();
        services.AddSingleton<EventJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<EventJobs>());
        return services;
    }
}
