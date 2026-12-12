using Zelvo.Notifications;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Reviews;

/// <summary>Registers post-incident reviews (module 24, task P1) in the API.</summary>
internal static class ReviewSetup
{
    public static IServiceCollection AddZelvoReviews(this IServiceCollection services)
    {
        services.AddScoped<ReviewService>();
        services.AddSingleton<IMissingTranslationSource, ReviewMissingTranslations>();
        services.AddSingleton<ReviewJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<ReviewJobs>());
        return services;
    }

    public static RouteGroupBuilder MapZelvoReviewEndpoints(this RouteGroupBuilder group) => group.MapReviewEndpoints();
}

/// <summary>Approved reviews that miss a language (LANG-5).</summary>
internal sealed class ReviewMissingTranslations : IMissingTranslationSource
{
    public async Task<IReadOnlyList<MissingTranslation>> FindAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var reviews = await db.IncidentReviews.AsNoTracking().Where(r => r.Status == ReviewStatus.Approved)
            .Select(r => new { r.Id, r.Title, r.Summary }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var missing = new List<MissingTranslation>();
        foreach (var review in reviews)
        {
            if (!review.Title.IsComplete)
            {
                missing.Add(new MissingTranslation("incident_review", review.Id.ToString(), "title", review.Title.MissingLanguages));
            }

            if (!review.Summary.IsComplete)
            {
                missing.Add(new MissingTranslation("incident_review", review.Id.ToString(), "summary", review.Summary.MissingLanguages));
            }
        }

        return missing;
    }
}

/// <summary>
/// Starts the reviews a tenant requires (decision 16): every few minutes (<c>Reviews:Jobs:Interval</c>,
/// 5 minutes by default) in the tenants whose reviews are required (<c>zelvo_review_job_tenants()</c>),
/// under an advisory lock per tenant, each resolved or closed major incident of the last 30 days
/// without a review gets one, with its timeline and impact, drafted by the AI when the feature is
/// on. Does nothing without module 24 in the license.
/// </summary>
internal sealed partial class ReviewJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReviewJobs> logger, TimeProvider time) : BackgroundService
{
    /// <summary>Most reviews started in one tenant per run.</summary>
    public const int MaxPerRun = 20;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Reviews:Jobs:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var (id, slug) in (scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.PostIncidentReviews) ? await TenantsAsync(stoppingToken) : []))
                {
                    await RunTenantAsync(id, slug, time.GetUtcNow(), stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(configuration.GetValue("Reviews:Jobs:Interval", TimeSpan.FromMinutes(5)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests call it): the number of reviews started, or null when another run holds the lock.</summary>
    public async Task<int?> RunTenantAsync(Guid tenantId, string slug, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "reviews.required", "Post-incident reviews");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.reviews'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                return await StartRequiredAsync(scope.ServiceProvider, db, now, cancellationToken);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.reviews'), hashtext(@tenant))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<int> StartRequiredAsync(IServiceProvider services, ZelvoDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var settings = services.GetRequiredService<TenantSettingsStore>();
        if ((await settings.GetAsync(ReviewSettings.Value, cancellationToken)).Mode != ReviewMode.Required)
        {
            return 0;
        }

        var since = now.AddDays(-30);
        var reviewed = db.IncidentReviews.Select(r => r.IncidentId);
        var incidents = await db.Tickets.Include(t => t.Incident)
            .Where(t => t.Type == TicketType.Incident && t.Incident!.IsMajor && (t.State == TicketState.Resolved || t.State == TicketState.Closed)
                && t.ResolvedAt >= since && t.AnonymisedAt == null && !reviewed.Contains(t.Id))
            .OrderBy(t => t.ResolvedAt).Take(MaxPerRun).ToListAsync(cancellationToken);
        var reviews = services.GetRequiredService<ReviewService>();
        var draft = incidents.Count > 0 && (await reviews.AvailabilityAsync(cancellationToken)).Available;
        foreach (var incident in incidents)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var review = await reviews.CreateAsync(incident, null, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            // Task M4 (decision 22): the incident managers are told that Zelvo started the review.
            if (services.GetService<PendingNotifications>() is { } notifications
                && await ReviewEndpoints.ManagersAsync(db, cancellationToken) is { Count: > 0 } managers)
            {
                notifications.Add(new NotificationRequest(NotificationEvents.ReviewStarted, managers, await ReviewEndpoints.ValuesAsync(db, review, cancellationToken),
                    $"/reviews/{review.Id}", TicketId: review.IncidentId));
                await db.SaveChangesAsync(cancellationToken);
            }
            if (draft)
            {
                // A failed draft leaves the review to the incident manager.
                await reviews.DraftAsync(review, incident, review.Language, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return incidents.Count;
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
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_review_job_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The post-incident review job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
