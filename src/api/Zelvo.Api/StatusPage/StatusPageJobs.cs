using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.StatusPage;

/// <summary>What one tenant's status job run did.</summary>
internal sealed record StatusJobRun(int Published, int Waiting, int Started, int Completed);

/// <summary>
/// The status job (module 26, task N3), in the API every <c>StatusPage:Jobs:Interval</c> (one
/// minute) for tenants with components (<c>zelvo_status_page_tenants()</c>), under an advisory lock
/// per tenant: planned maintenance starts and ends at its planned times with an update in both
/// languages, and Zelvo's suggested statuses are looked at again (published at once with automatic
/// publishing). Does nothing while the status page is off or module 26 is not licensed.
/// </summary>
internal sealed partial class StatusPageJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<StatusPageJobs> logger, TimeProvider time) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("StatusPage:Jobs:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.StatusPage))
                {
                    foreach (var (id, slug) in await TenantsAsync(stoppingToken))
                    {
                        await RunTenantAsync(id, slug, time.GetUtcNow(), stoppingToken);
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(configuration.GetValue("StatusPage:Jobs:Interval", TimeSpan.FromMinutes(1)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests call it); null when another instance holds the lock or the page is off.</summary>
    public async Task<StatusJobRun?> RunTenantAsync(Guid tenantId, string slug, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "statuspage.job", "Status page");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<TenantSettingsStore>();
        if (!(await settings.GetAsync(StatusPageSettings.Page, cancellationToken)).Enabled)
        {
            return null;
        }

        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.status-job'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                var (started, completed) = await MaintenanceAsync(db, now, cancellationToken);
                var (published, waiting) = await StatusPageCore.RefreshAsync(db, settings, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                scope.ServiceProvider.GetRequiredService<StatusPageCache>().Forget(tenantId);
                await AfterAsync(scope.ServiceProvider, now, cancellationToken);
                return new StatusJobRun(published, waiting, started, completed);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.status-job'), hashtext(@tenant))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Task N4 adds subscriptions' messages and the static copy here.</summary>
    private static Task AfterAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Planned maintenance starts at its start and is completed at its end, each with an update in both languages.</summary>
    private static async Task<(int Started, int Completed)> MaintenanceAsync(ZelvoDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var due = await db.StatusIncidents
            .Where(i => i.Kind == StatusIncidentKind.Maintenance
                && ((i.State == StatusIncidentState.Scheduled && i.ScheduledStart <= now) || (i.State == StatusIncidentState.InProgress && i.ScheduledEnd <= now)))
            .ToListAsync(cancellationToken);
        var (started, completed) = (0, 0);
        foreach (var notice in due)
        {
            if (notice.State == StatusIncidentState.Scheduled && notice.ScheduledEnd > now)
            {
                await StatusPageEndpoints.PostAsync(db, notice, StatusIncidentState.InProgress,
                    new LocalizedText("The planned maintenance has started.", "بدأت أعمال الصيانة المجدولة."), null, null, now, cancellationToken);
                started++;
            }
            else
            {
                await StatusPageEndpoints.PostAsync(db, notice, StatusIncidentState.Completed,
                    new LocalizedText("The planned maintenance is complete.", "اكتملت أعمال الصيانة المجدولة."), null, null, now, cancellationToken);
                completed++;
            }
        }

        return (started, completed);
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
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_status_page_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The status job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>Registers the status page (module 26, task N3) in the API.</summary>
internal static class StatusPageSetup
{
    public static IServiceCollection AddZelvoStatusPage(this IServiceCollection services)
    {
        services.AddSingleton<StatusPageCache>();
        services.AddSingleton<StatusPageJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<StatusPageJobs>());
        return services;
    }

    public static RouteGroupBuilder MapZelvoStatusPageEndpoints(this RouteGroupBuilder group) =>
        group.MapStatusPageEndpoints().MapStatusPagePublicEndpoints();
}
