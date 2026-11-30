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

    /// <summary>
    /// Task N4: subscriptions not confirmed within 7 days, and confirmed ones older than the
    /// tenant's retention period for unused accounts (Settings → Privacy, when set), are removed;
    /// then the static copy is published when it changed or every few minutes.
    /// </summary>
    private static async Task AfterAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ZelvoDbContext>();
        var pendingBefore = now - StatusSubscriptions.PendingLifetime;
        await db.StatusSubscribers.Where(s => s.State == SubscriberState.Pending && s.CreatedAt < pendingBefore).ExecuteDeleteAsync(cancellationToken);
        var retention = await services.GetRequiredService<TenantSettingsStore>().GetAsync(Privacy.PrivacySettings.Retention, cancellationToken);
        if (retention.InactiveAccountDays is { } days)
        {
            var before = now.AddDays(-days);
            await db.StatusSubscribers.Where(s => s.State == SubscriberState.Active && s.ConfirmedAt < before).ExecuteDeleteAsync(cancellationToken);
        }

        await PublishSnapshotAsync(services, now, cancellationToken);
    }

    /// <summary>Task N4 (decision 5): publishes the static copy when it changed, and every few minutes; the outcome is kept in <c>status_snapshots</c>.</summary>
    internal static async Task PublishSnapshotAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var target = services.GetRequiredService<IStatusSnapshotTarget>();
        if (target is NoSnapshotTarget)
        {
            return;
        }

        var db = services.GetRequiredService<ZelvoDbContext>();
        var tenant = services.GetRequiredService<ITenantContext>();
        var settings = services.GetRequiredService<TenantSettingsStore>();
        var options = services.GetRequiredService<StatusSnapshotOptions>();
        var page = await settings.GetAsync(StatusPageSettings.Page, cancellationToken);
        var summary = await StatusPageCore.SummaryAsync(db, page, now, cancellationToken);
        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == tenant.TenantId).Select(t => t.Name).SingleAsync(cancellationToken);
        var language = await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken);
        var webUrl = services.GetRequiredService<Zelvo.Notifications.NotificationOptions>().WebUrl;
        var files = StatusSnapshotBuilder.Build(summary, organisation, language, StatusPagePublicEndpoints.PageUrl(page.Host, webUrl, language), options.SubscribeUrl);
        var hash = StatusSnapshotBuilder.Hash(files);
        var snapshot = await db.StatusSnapshots.SingleOrDefaultAsync(s => s.TenantId == tenant.TenantId, cancellationToken);
        if (snapshot is null)
        {
            snapshot = new StatusSnapshot { TenantId = tenant.TenantId!.Value };
            db.StatusSnapshots.Add(snapshot);
        }

        if (snapshot.ContentHash == hash && snapshot.Error is null && snapshot.PublishedAt is { } last && now - last < options.RepublishEvery)
        {
            return;
        }

        snapshot.AttemptedAt = now;
        try
        {
            await target.PublishAsync(tenant.Slug!, files, cancellationToken);
            snapshot.PublishedAt = now;
            snapshot.ContentHash = hash;
            snapshot.Error = null;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or Zelvo.Integrations.OutboundRequestBlockedException
            or Amazon.Runtime.AmazonServiceException or Amazon.Runtime.AmazonClientException or IOException)
        {
            var error = $"{exception.GetType().Name}: {exception.Message}";
            snapshot.Error = error.Length <= StatusSnapshot.ErrorMaxLength ? error : error[..StatusSnapshot.ErrorMaxLength];
        }

        await db.SaveChangesAsync(cancellationToken);
    }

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
        // Task N4 (decision 5): the static copy's target, set by the operator.
        services.AddSingleton(sp => StatusSnapshotOptions.Read(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<IStatusSnapshotTarget>(sp => sp.GetRequiredService<StatusSnapshotOptions>() switch
        {
            { Target: SnapshotTargetKind.Http } o => new HttpSnapshotTarget(o),
            { Target: SnapshotTargetKind.S3 } o => new S3SnapshotTarget(o),
            _ => new NoSnapshotTarget(),
        });
        services.AddSingleton<StatusPageJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<StatusPageJobs>());
        return services;
    }

    public static RouteGroupBuilder MapZelvoStatusPageEndpoints(this RouteGroupBuilder group) =>
        group.MapStatusPageEndpoints().MapStatusPagePublicEndpoints().MapStatusSubscriptionEndpoints();
}
