using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Ai;
using Zelvo.Ai.Features;
using Zelvo.Api.Identity;
using Zelvo.Api.Installation;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Improvement;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Improvement;

/// <summary>
/// Customer voice theme settings of a tenant (module 25, task P2), in Settings → Improvement.
/// </summary>
/// <param name="Enabled">Look for themes (needs the AI feature <c>voiceThemes</c>).</param>
/// <param name="WindowDays">How far back complaints and suggestions are compared, 30–180 days.</param>
/// <param name="MinimumRecords">Fewest records for a theme, 3–100.</param>
public sealed record VoiceThemeSettingsValue(bool Enabled, int WindowDays, int MinimumRecords)
{
    /// <summary>Product owner decision 17: the last 90 days, five records or more.</summary>
    public static VoiceThemeSettingsValue Default { get; } = new(true, 90, 5);

    /// <summary>Every value in its range.</summary>
    public bool IsValid() => WindowDays is >= 30 and <= 180 && MinimumRecords is >= 3 and <= 100;
}

/// <summary>What one theme run found.</summary>
/// <param name="Made">New themes.</param>
/// <param name="Joined">Records that joined open themes.</param>
/// <param name="Skipped">Why nothing was looked at: <c>off</c>, <c>ai-off</c> or <c>limit-reached</c>; null when it ran.</param>
public sealed record VoiceThemeRun(int Made, int Joined, string? Skipped);

/// <summary>
/// Finds customer voice themes (module 25, task P2; product owner decision 17). Complaints and
/// suggestions of the last 30–180 days (inquiries left out) are grouped on Zelvo's side by their
/// English and Arabic words (H2's <see cref="SimilarIncidentGroups"/>); a group mostly made of an
/// open theme's records adds its new records to that theme, groups mostly made of a dismissed theme's
/// records are left alone, and the others (at most <see cref="MaxNamedPerRun"/> a run) are named and
/// described by the AI in both languages (<see cref="VoiceThemeNamer"/>, requesters masked).
/// </summary>
internal sealed class VoiceThemeDetector(ZelvoDbContext db, TenantSettingsStore settings, IAiGateway gateway, VoiceThemeNamer namer, IAuditLog audit, ITenantContext? tenant = null)
{
    /// <summary>Most groups sent to the AI in one run.</summary>
    public const int MaxNamedPerRun = 8;

    /// <summary>Most records compared.</summary>
    public const int MaxCompared = 3000;

    public static SettingDefinition<VoiceThemeSettingsValue> Settings { get; } =
        new("improvement.themes", VoiceThemeSettingsValue.Default, Permissions.ImprovementManage, v => v.IsValid());

    /// <summary>One run; task T1: once for the organisation's own records and once per client, so a theme never mixes clients.</summary>
    public async Task<VoiceThemeRun> RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var total = new VoiceThemeRun(0, 0, null);
        await ClientWork.ForEachPartitionAsync(tenant, db, async () =>
        {
            var run = await RunPartitionAsync(now, cancellationToken).ConfigureAwait(false);
            total = new VoiceThemeRun(total.Made + run.Made, total.Joined + run.Joined, run.Skipped);
        }, cancellationToken).ConfigureAwait(false);
        return total;
    }

    private async Task<VoiceThemeRun> RunPartitionAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(Settings, cancellationToken).ConfigureAwait(false);
        if (!value.Enabled)
        {
            return new VoiceThemeRun(0, 0, "off");
        }

        var availability = (await gateway.AvailabilityAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(a => a.Feature == AiFeatures.VoiceThemes);
        if (availability is not { Available: true })
        {
            return new VoiceThemeRun(0, 0, availability?.Reason ?? "ai-off");
        }

        var since = now.AddDays(-value.WindowDays);
        var rows = await db.Tickets.AsNoTracking()
            .Where(t => (t.Type == TicketType.Complaint || t.Type == TicketType.Suggestion) && t.CreatedAt >= since && t.CreatedAt <= now && t.AnonymisedAt == null)
            .OrderByDescending(t => t.CreatedAt).Take(MaxCompared)
            .Select(t => new { t.Id, t.Type, t.Title, t.Description, t.CategoryId, t.CreatedAt, t.RequesterId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var groups = SimilarIncidentGroups.Find([.. rows.Select(r => new GroupedIncident(r.Id, r.Title, r.Description, r.CategoryId, r.CreatedAt))], value.MinimumRecords);
        if (groups.Count == 0)
        {
            return new VoiceThemeRun(0, 0, null);
        }

        var ids = rows.Select(r => r.Id).ToList();
        var placed = await db.VoiceThemeRecords.AsNoTracking().Where(r => ids.Contains(r.TicketId))
            .ToDictionaryAsync(r => r.TicketId, r => r.ThemeId, cancellationToken).ConfigureAwait(false);
        var themeIds = placed.Values.Distinct().ToList();
        var themes = await db.VoiceThemes.Where(t => themeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken).ConfigureAwait(false);
        var byId = rows.ToDictionary(r => r.Id);

        var made = 0;
        var joined = 0;
        var named = 0;
        foreach (var group in groups)
        {
            // The theme most of the group already belongs to (following merges).
            var best = group.Where(r => placed.ContainsKey(r.Id)).GroupBy(r => Resolve(themes, placed[r.Id]))
                .Select(g => (Theme: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).FirstOrDefault();
            if (best.Theme is { } theme && best.Count * 2 >= group.Count)
            {
                if (theme.Status == VoiceThemeStatus.Open)
                {
                    foreach (var record in group.Where(r => !placed.ContainsKey(r.Id)))
                    {
                        if (theme.RecordCount >= VoiceTheme.MaxRecords)
                        {
                            break;
                        }

                        db.VoiceThemeRecords.Add(new VoiceThemeRecord { ThemeId = theme.Id, TicketId = record.Id });
                        placed[record.Id] = theme.Id;
                        theme.RecordCount++;
                        theme.WindowEnd = record.CreatedAt > theme.WindowEnd ? record.CreatedAt : theme.WindowEnd;
                        theme.WindowStart = record.CreatedAt < theme.WindowStart ? record.CreatedAt : theme.WindowStart;
                        theme.UpdatedAt = DateTimeOffset.UtcNow;
                        joined++;
                    }
                }

                // Dismissed themes stay dismissed; one the AI did not confirm is named again only once it doubled.
                if (theme.Status != VoiceThemeStatus.NotConfirmed || group.Count < theme.RecordCount * 2)
                {
                    continue;
                }
            }

            var fresh = group.Where(r => !placed.TryGetValue(r.Id, out var t) || themes.GetValueOrDefault(t)?.Status == VoiceThemeStatus.NotConfirmed).ToList();
            if (fresh.Count < value.MinimumRecords)
            {
                continue;
            }

            if (named >= MaxNamedPerRun)
            {
                break;
            }

            var requesterIds = fresh.Select(r => byId[r.Id].RequesterId).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => requesterIds.Contains(u.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
            var types = fresh.ToDictionary(r => r.Id, r => byId[r.Id].Type == TicketType.Complaint ? "complaint" : "suggestion");
            var naming = await namer.NameAsync(fresh, types, AgentAssist.People([.. people]), cancellationToken).ConfigureAwait(false);
            named++;
            if (!naming.Call.Succeeded)
            {
                if (naming.Call.ErrorCode is "ai-off" or "limit-reached")
                {
                    break;
                }

                continue;
            }

            var shared = naming.Shared && naming.Members.Count >= value.MinimumRecords;
            var kept = (shared ? naming.Members : fresh).Take(VoiceTheme.MaxRecords).ToList();

            // Records of an earlier unconfirmed theme move to the new one.
            var moving = kept.Where(r => placed.ContainsKey(r.Id)).Select(r => r.Id).ToList();
            if (moving.Count > 0)
            {
                await db.VoiceThemeRecords.Where(r => moving.Contains(r.TicketId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                foreach (var previous in moving.Select(m => themes.GetValueOrDefault(placed[m])).OfType<VoiceTheme>())
                {
                    previous.RecordCount = Math.Max(0, previous.RecordCount - 1);
                }
            }

            var created = new VoiceTheme
            {
                Status = shared ? VoiceThemeStatus.Open : VoiceThemeStatus.NotConfirmed,
                Title = naming.Title.HasAnyValue ? naming.Title : new Data.Localization.LocalizedText(kept[0].Title.Length > VoiceTheme.TitleMaxLength ? kept[0].Title[..VoiceTheme.TitleMaxLength] : kept[0].Title, null),
                Description = naming.Description,
                Confidence = naming.Confidence,
                AiCallId = naming.Call.CallId,
                RecordCount = kept.Count,
                WindowStart = kept.Min(r => r.CreatedAt),
                WindowEnd = kept.Max(r => r.CreatedAt),
            };
            db.VoiceThemes.Add(created);
            themes[created.Id] = created;
            foreach (var record in kept)
            {
                db.VoiceThemeRecords.Add(new VoiceThemeRecord { ThemeId = created.Id, TicketId = record.Id });
                placed[record.Id] = created.Id;
            }

            if (shared)
            {
                Audit(audit, created, "improvement.theme.made");
                made++;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new VoiceThemeRun(made, joined, null);
    }

    private static VoiceTheme? Resolve(Dictionary<Guid, VoiceTheme> themes, Guid id)
    {
        var theme = themes.GetValueOrDefault(id);
        for (var hops = 0; hops < 10 && theme is { Status: VoiceThemeStatus.Merged, MergedIntoId: { } into } && themes.TryGetValue(into, out var next); hops++)
        {
            theme = next;
        }

        return theme;
    }

    internal static void Audit(IAuditLog audit, VoiceTheme theme, string action, IReadOnlyDictionary<string, object?>? more = null)
    {
        var details = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["records"] = theme.RecordCount,
            ["confidence"] = theme.Confidence,
            ["aiCallId"] = theme.AiCallId,
        };
        foreach (var (key, value) in more ?? new Dictionary<string, object?>())
        {
            details[key] = value;
        }

        audit.Add(AuditCategory.Change, action, "voice_theme", theme.Id.ToString(), details);
    }
}

/// <summary>
/// Looks for customer voice themes (module 25, task P2) once a week (<c>Improvement:Themes:Interval</c>)
/// in the tenants that have themes on (<c>zelvo_voice_theme_tenants()</c>), under an advisory lock per
/// tenant so several API instances never do it twice. Does nothing without module 25 in the license.
/// </summary>
internal sealed partial class VoiceThemeJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<VoiceThemeJobs> logger, TimeProvider time) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Improvement:Themes:Jobs:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var (id, slug) in (scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.ContinualImprovement) ? await TenantsAsync(stoppingToken) : []))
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
                await Task.Delay(configuration.GetValue("Improvement:Themes:Interval", TimeSpan.FromDays(7)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests and "Look now" call it); null when another run holds the lock.</summary>
    public async Task<VoiceThemeRun?> RunTenantAsync(Guid tenantId, string slug, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "improvement.themes", "Customer voice themes");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.voice-themes'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                return await scope.ServiceProvider.GetRequiredService<VoiceThemeDetector>().RunAsync(now, cancellationToken);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.voice-themes'), hashtext(@tenant))", CancellationToken.None);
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
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_voice_theme_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The customer voice theme job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
