using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Identity;
using Zelvo.Data.Improvement;
using Zelvo.Data.Tenancy;
using Zelvo.Notifications;

namespace Zelvo.Api.Improvement;

/// <summary>
/// Due and overdue alerts of the continual improvement register (task M4, Phase 4 plan decision
/// 22): an item that is not done or rejected and whose target date is within
/// <see cref="WarningDays"/> days is announced once per target date (<c>improvement.due</c>), and
/// once more when the date has passed (<c>improvement.overdue</c>), to its owner, or, without an
/// active owner, to the team leads of its owner group. Changing the target date announces the new one.
/// </summary>
internal sealed class ImprovementDueAlerts(ZelvoDbContext db, PendingNotifications notifications, IAuditLog audit)
{
    /// <summary>Days before the target date when the owner is told it is coming.</summary>
    public const int WarningDays = 7;

    /// <summary>Most items looked at in one run.</summary>
    private const int MaxItems = 500;

    public async Task<int> RunAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var until = today.AddDays(WarningDays);
        var items = await db.ImprovementItems
            .Where(i => i.TargetDate != null && i.Status != ImprovementStatus.Done && i.Status != ImprovementStatus.Rejected
                && ((i.TargetDate < today && (i.OverdueAlertedFor == null || i.OverdueAlertedFor != i.TargetDate))
                    || (i.TargetDate >= today && i.TargetDate <= until && (i.DueAlertedFor == null || i.DueAlertedFor != i.TargetDate))))
            .OrderBy(i => i.TargetDate).Take(MaxItems).ToListAsync(cancellationToken).ConfigureAwait(false);
        var sent = 0;
        foreach (var item in items)
        {
            var target = item.TargetDate!.Value;
            var overdue = target < today;
            var recipients = await RecipientsAsync(item, cancellationToken).ConfigureAwait(false);
            if (recipients.Count > 0)
            {
                notifications.Add(new NotificationRequest(overdue ? NotificationEvents.ImprovementOverdue : NotificationEvents.ImprovementDue, recipients,
                    new Dictionary<string, PlaceholderValue>(StringComparer.Ordinal)
                    {
                        [Placeholders.ImprovementNumber] = PlaceholderValue.OfText(item.Number),
                        [Placeholders.ImprovementTitle] = PlaceholderValue.OfText(item.Title),
                        [Placeholders.ImprovementTargetDate] = PlaceholderValue.OfText(target.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                    }, $"/improvement/{item.Id}"));
            }

            if (overdue)
            {
                item.OverdueAlertedFor = target;
                // An item first seen after its date passed is not told it is coming as well.
                item.DueAlertedFor = target;
            }
            else
            {
                item.DueAlertedFor = target;
            }

            audit.Add(AuditCategory.Admin, overdue ? "improvement.item.overdue-alerted" : "improvement.item.due-alerted", "improvement_item", item.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["number"] = item.Number,
                    ["targetDate"] = target.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    ["notified"] = recipients.Count,
                });
            sent++;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return sent;
    }

    private async Task<List<Guid>> RecipientsAsync(ImprovementItem item, CancellationToken cancellationToken)
    {
        if (item.OwnerId is { } owner
            && await db.Users.AsNoTracking().AnyAsync(u => u.Id == owner && u.Status == UserStatus.Active && u.ErasedAt == null, cancellationToken).ConfigureAwait(false))
        {
            return [owner];
        }

        if (item.OwnerGroupId is not { } group)
        {
            return [];
        }

        return await db.SupportGroupMembers.AsNoTracking()
            .Where(m => m.GroupId == group && m.IsLead && m.User!.Status == UserStatus.Active && m.User.ErasedAt == null)
            .Select(m => m.UserId).Distinct().Take(50).ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Runs <see cref="ImprovementDueAlerts"/> every hour for every tenant with items that have a target date.</summary>
internal sealed partial class ImprovementJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ImprovementJobs> logger, TimeProvider time)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Improvement:Jobs:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var (id, slug) in (scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.ContinualImprovement) ? await TenantsAsync(stoppingToken) : []))
                {
                    await RunTenantAsync(id, slug, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(configuration.GetValue("Improvement:Jobs:Interval", TimeSpan.FromHours(1)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's alerts; -1 when another instance holds its lock.</summary>
    public async Task<int> RunTenantAsync(Guid tenantId, string slug, DateOnly today, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "improvement.jobs", "Improvement jobs");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.improvement-jobs'), hashtext(@tenant))", cancellationToken))
            {
                return -1;
            }

            try
            {
                return await scope.ServiceProvider.GetRequiredService<ImprovementDueAlerts>().RunAsync(today, cancellationToken);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.improvement-jobs'), hashtext(@tenant))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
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
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_improvement_job_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The improvement jobs failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
