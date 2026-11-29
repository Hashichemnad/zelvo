using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Conventions;
using Zelvo.Api.Installation;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Identity;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Tickets;
using Zelvo.Tickets.Forms;

namespace Zelvo.Api.Improvement;

/// <summary>What one survey run sent.</summary>
public sealed record SurveyRun(int Invited, int Skipped);

/// <summary>
/// Sends surveys (module 25, task P3; decision 19). After resolution: tickets of the survey's record
/// types, services and groups resolved since the last look, sampled by a fixed hash of the ticket and
/// survey (so the same share whatever the order), to their requester. To an audience: at each run,
/// every active person in its groups, roles, departments or customer groups. Nobody is asked more
/// than once in the tenant's period (Settings → Surveys, 30 days), never the anonymous account or
/// erased people, and each invitation is a <c>survey.invited</c> notification (in the app, by email
/// and by WhatsApp or SMS for people who turned them on).
/// </summary>
internal sealed class SurveySender(ZelvoDbContext db, TenantSettingsStore settings, IAuditLog audit, PendingNotifications notifications)
{
    /// <summary>Most invitations of one survey in one run.</summary>
    public const int MaxPerRun = 500;

    public async Task<SurveyRun> RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var surveys = await db.Surveys.Where(s => s.Active).OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var frequency = (await settings.GetAsync(SurveyEndpoints.Settings, cancellationToken).ConfigureAwait(false)).FrequencyDays;
        var recent = now.AddDays(-frequency);
        var invited = 0;
        var skipped = 0;
        foreach (var survey in surveys)
        {
            if (await FormResolver.PublishedAsync(db, survey.FormId, cancellationToken).ConfigureAwait(false) is null)
            {
                continue;
            }

            var (made, left) = survey.Trigger == SurveyTrigger.AfterResolution
                ? await AfterResolutionAsync(survey, now, recent, cancellationToken).ConfigureAwait(false)
                : await AudienceAsync(survey, now, recent, cancellationToken).ConfigureAwait(false);
            invited += made;
            skipped += left;
            survey.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return new SurveyRun(invited, skipped);
    }

    private async Task<(int Made, int Skipped)> AfterResolutionAsync(Survey survey, DateTimeOffset now, DateTimeOffset recent, CancellationToken cancellationToken)
    {
        var since = survey.CheckedUntil ?? now;
        var filters = SurveyEndpoints.FiltersOf(survey);
        var types = filters.RecordTypes.Count == 0 ? [TicketType.Incident, TicketType.ServiceRequest, TicketType.Complaint, TicketType.Inquiry, TicketType.Suggestion, TicketType.Custom] : filters.RecordTypes.ToArray();
        var query = db.Tickets.AsNoTracking().Where(t => t.ResolvedAt > since && t.ResolvedAt <= now && types.Contains(t.Type) && t.AnonymisedAt == null);
        if (filters.GroupIds.Count > 0)
        {
            query = query.Where(t => t.GroupId != null && filters.GroupIds.Contains(t.GroupId.Value));
        }

        if (filters.ServiceIds.Count > 0)
        {
            var requests = db.Set<Data.Catalog.ServiceRequestDetails>().Where(r => filters.ServiceIds.Contains(r.ServiceId)).Select(r => r.TicketId);
            var voice = db.CustomerVoiceRecords.Where(v => v.ServiceId != null && filters.ServiceIds.Contains(v.ServiceId.Value)).Select(v => v.TicketId);
            query = query.Where(t => requests.Contains(t.Id) || voice.Contains(t.Id));
        }

        var tickets = await query.OrderBy(t => t.ResolvedAt).Take(MaxPerRun * 4).Select(t => new { t.Id, t.Number, t.RequesterId, t.ResolvedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var made = 0;
        var skipped = 0;
        var asked = await RecentlyAskedAsync(tickets.Select(t => t.RequesterId), recent, cancellationToken).ConfigureAwait(false);
        var people = await PeopleAsync(tickets.Select(t => t.RequesterId), cancellationToken).ConfigureAwait(false);
        foreach (var ticket in tickets)
        {
            survey.CheckedUntil = ticket.ResolvedAt;
            if (made >= MaxPerRun)
            {
                break;
            }

            if (!InSample(survey, ticket.Id) || !people.Contains(ticket.RequesterId) || asked.Contains(ticket.RequesterId))
            {
                skipped++;
                continue;
            }

            Invite(survey, ticket.RequesterId, ticket.Id, ticket.Number, ticket.Id.ToString(), now);
            asked.Add(ticket.RequesterId);
            made++;
        }

        if (tickets.Count < MaxPerRun * 4 && made < MaxPerRun)
        {
            survey.CheckedUntil = now;
        }

        return (made, skipped);
    }

    private async Task<(int Made, int Skipped)> AudienceAsync(Survey survey, DateTimeOffset now, DateTimeOffset recent, CancellationToken cancellationToken)
    {
        if (survey.NextRunAt is not { } due || due > now)
        {
            return (0, 0);
        }

        var audience = SurveyEndpoints.AudienceOf(survey);
        var members = new HashSet<Guid>();
        members.UnionWith(await db.SupportGroupMembers.AsNoTracking().Where(m => audience.GroupIds.Contains(m.GroupId)).Select(m => m.UserId).ToListAsync(cancellationToken).ConfigureAwait(false));
        members.UnionWith(await db.Users.AsNoTracking().Where(u => u.Roles.Any(r => audience.RoleKeys.Contains(r.Role!.Key))).Select(u => u.Id).ToListAsync(cancellationToken).ConfigureAwait(false));
        members.UnionWith(await db.Users.AsNoTracking().Where(u => u.DepartmentId != null && audience.DepartmentIds.Contains(u.DepartmentId.Value)).Select(u => u.Id).ToListAsync(cancellationToken).ConfigureAwait(false));
        if (audience.CustomerGroupIds.Count > 0)
        {
            // B3's membership: added by name, or by the email domain.
            members.UnionWith(await db.CustomerGroupMembers.AsNoTracking().Where(m => audience.CustomerGroupIds.Contains(m.GroupId)).Select(m => m.UserId)
                .ToListAsync(cancellationToken).ConfigureAwait(false));
            var domains = (await db.CustomerGroups.AsNoTracking().Where(g => audience.CustomerGroupIds.Contains(g.Id) && g.Active).ToListAsync(cancellationToken).ConfigureAwait(false))
                .SelectMany(g => g.EmailDomains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (domains.Count > 0)
            {
                var emails = await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active && u.Email != null).Select(u => new { u.Id, u.Email })
                    .ToListAsync(cancellationToken).ConfigureAwait(false);
                members.UnionWith(emails.Where(e => e.Email!.Split('@') is [_, var domain] && domains.Contains(domain)).Select(e => e.Id));
            }
        }

        var people = await PeopleAsync(members, cancellationToken).ConfigureAwait(false);
        var asked = await RecentlyAskedAsync(members, recent, cancellationToken).ConfigureAwait(false);
        var occurrence = due.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var made = 0;
        var skipped = 0;
        foreach (var person in members.Where(people.Contains).Order())
        {
            if (made >= MaxPerRun * 4 || asked.Contains(person)
                || await db.SurveyInvitations.AnyAsync(i => i.SurveyId == survey.Id && i.UserId == person && i.Occurrence == occurrence, cancellationToken).ConfigureAwait(false))
            {
                skipped++;
                continue;
            }

            Invite(survey, person, null, null, occurrence, now);
            made++;
        }

        survey.NextRunAt = survey.Frequency switch
        {
            SurveyFrequency.Days => due.AddDays(survey.Interval),
            SurveyFrequency.Weeks => due.AddDays(7 * survey.Interval),
            SurveyFrequency.Months => due.AddMonths(survey.Interval),
            _ => null,
        };
        if (survey.NextRunAt is null)
        {
            survey.Active = false;
        }

        return (made, skipped);
    }

    /// <summary>The share of resolved tickets sampled, by a fixed hash of the ticket and the survey.</summary>
    internal static bool InSample(Survey survey, Guid ticketId)
    {
        if (survey.SamplePercent >= 100)
        {
            return true;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{survey.Id:N}{ticketId:N}"));
        return BitConverter.ToUInt32(hash, 0) % 100 < survey.SamplePercent;
    }

    private void Invite(Survey survey, Guid person, Guid? ticketId, string? ticketNumber, string occurrence, DateTimeOffset now)
    {
        var invitation = new SurveyInvitation
        {
            SurveyId = survey.Id, UserId = person, TicketId = ticketId, Occurrence = occurrence, SentAt = now, ExpiresAt = now.AddDays(survey.ExpiryDays),
        };
        db.SurveyInvitations.Add(invitation);
        var values = new Dictionary<string, PlaceholderValue>(StringComparer.Ordinal)
        {
            [Placeholders.SurveyName] = new() { En = survey.Name.En ?? survey.Name.Ar, Ar = survey.Name.Ar ?? survey.Name.En },
            [Placeholders.TicketNumber] = new() { Text = ticketNumber ?? string.Empty },
        };
        notifications.Add(new NotificationRequest(NotificationEvents.SurveyInvited, [person], values, $"/surveys/{invitation.Id}", ticketId));
        audit.Add(AuditCategory.Change, "surveys.invited", "survey", survey.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["invitationId"] = invitation.Id, ["ticketId"] = survey.Anonymous ? null : ticketId });
    }

    private async Task<HashSet<Guid>> RecentlyAskedAsync(IEnumerable<Guid> people, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var ids = people.Distinct().ToList();
        return [.. await db.SurveyInvitations.AsNoTracking().Where(i => ids.Contains(i.UserId) && i.SentAt >= since).Select(i => i.UserId).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false)];
    }

    // Active people who can sign in to answer: not the anonymous or system accounts, not erased.
    private async Task<HashSet<Guid>> PeopleAsync(IEnumerable<Guid> people, CancellationToken cancellationToken)
    {
        var ids = people.Distinct().ToList();
        var rows = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Status == UserStatus.Active && u.ErasedAt == null)
            .Select(u => new { u.Id, u.Subject }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(r => !AnonymousAccounts.IsSystem(r.Subject)).Select(r => r.Id)];
    }
}

/// <summary>
/// Sends surveys every <c>Improvement:Surveys:Interval</c> (5 minutes by default) in the tenants that
/// have an active survey (<c>zelvo_survey_tenants()</c>), under an advisory lock per tenant. Does
/// nothing without module 25 in the license.
/// </summary>
internal sealed partial class SurveyJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<SurveyJobs> logger, TimeProvider time) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Improvement:Surveys:Jobs:Enabled", true))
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
                await Task.Delay(configuration.GetValue("Improvement:Surveys:Interval", TimeSpan.FromMinutes(5)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests call it); null when another run holds the lock.</summary>
    public async Task<SurveyRun?> RunTenantAsync(Guid tenantId, string slug, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "surveys.sender", "Experience surveys");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.surveys'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                return await scope.ServiceProvider.GetRequiredService<SurveySender>().RunAsync(now, cancellationToken);
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.surveys'), hashtext(@tenant))", CancellationToken.None);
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
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_survey_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The survey job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>A question's answers.</summary>
/// <param name="Key">The field.</param>
/// <param name="Label">Its label.</param>
/// <param name="Type">Its type.</param>
/// <param name="Answered">How many answered it.</param>
/// <param name="Average">Average of number, score and effort answers.</param>
/// <param name="Counts">Answers per option or value.</param>
/// <param name="Texts">The latest text answers (at most 20), without who wrote them.</param>
internal sealed record SurveyQuestionResult(string Key, LocalizedTextDto Label, FieldType Type, int Answered, double? Average, IReadOnlyList<SurveyCount> Counts, IReadOnlyList<string> Texts);

/// <summary>Answers with one value.</summary>
internal sealed record SurveyCount(string Value, LocalizedTextDto? Label, int Count);

/// <summary>Answers of a service, group or month.</summary>
internal sealed record SurveyGroupResult(string Key, Guid? Id, LocalizedTextDto? Name, int Responses, double? AverageScore, double? AverageEffort);

/// <summary>A survey's results over a period.</summary>
internal sealed record SurveyResults(
    Guid Id, DateTimeOffset From, DateTimeOffset To, int Responses, double? AverageScore, double? NetScore, double? AverageEffort,
    IReadOnlyList<SurveyQuestionResult> Questions, IReadOnlyList<SurveyGroupResult> ByService, IReadOnlyList<SurveyGroupResult> ByGroup, IReadOnlyList<SurveyGroupResult> ByMonth);

/// <summary>Builds a survey's results (task P3): per question, service, group and month.</summary>
internal static class SurveyResultsBuilder
{
    public static async Task<SurveyResults> BuildAsync(ZelvoDbContext db, Survey survey, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var rows = await db.SurveyResponses.AsNoTracking().Where(r => r.SurveyId == survey.Id && r.SubmittedAt >= from && r.SubmittedAt < to)
            .OrderByDescending(r => r.SubmittedAt).Take(20_000).ToListAsync(cancellationToken).ConfigureAwait(false);
        var form = await FormResolver.PublishedAsync(db, survey.FormId, cancellationToken).ConfigureAwait(false);
        var fields = form?.PlainFields ?? [];
        var answers = rows.Select(r => Parse(r.Answers)).ToList();
        var questions = fields.Select(field =>
        {
            var values = answers.Select(a => a[field.Key]).Where(v => v is not null && !(v is JsonValue s && s.TryGetValue<string>(out var text) && text.Length == 0)).ToList();
            double? average = field.Type is FieldType.Number or FieldType.Score or FieldType.Effort
                ? values.Select(Number).OfType<double>().DefaultIfEmpty().Average() is var avg && values.Count > 0 ? Math.Round(avg, 2) : null
                : null;
            var counts = new List<SurveyCount>();
            if (field.Type is FieldType.Dropdown or FieldType.Radio)
            {
                foreach (var option in field.Options ?? [])
                {
                    counts.Add(new SurveyCount(option.Value, LocalizedTextDto.From(option.Label),
                        values.Count(v => v is JsonArray list ? list.Any(i => i?.ToString() == option.Value) : v?.ToString() == option.Value)));
                }
            }
            else if (field.Type is FieldType.Score or FieldType.Effort)
            {
                var (low, high) = FormDefinitionCheck.ScaleOf(field.Type);
                for (var n = low; n <= high; n++)
                {
                    var value = n.ToString(CultureInfo.InvariantCulture);
                    counts.Add(new SurveyCount(value, null, values.Count(v => v?.ToString() == value)));
                }
            }
            else if (field.Type == FieldType.Checkbox)
            {
                counts.Add(new SurveyCount("true", null, values.Count(v => v is JsonValue b && b.GetValueKind() == JsonValueKind.True)));
                counts.Add(new SurveyCount("false", null, values.Count(v => v is JsonValue b && b.GetValueKind() == JsonValueKind.False)));
            }

            var texts = field.Type is FieldType.Text or FieldType.RichText
                ? values.Select(v => v is JsonValue t && t.TryGetValue<string>(out var text) ? text : null).OfType<string>().Take(20).ToList()
                : [];
            return new SurveyQuestionResult(field.Key, LocalizedTextDto.From(field.Label), field.Type, values.Count, average, counts, texts);
        }).ToList();

        var serviceIds = rows.Select(r => r.ServiceId).OfType<Guid>().Distinct().ToList();
        var services = await db.CatalogServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken).ConfigureAwait(false);
        var groupIds = rows.Select(r => r.GroupId).OfType<Guid>().Distinct().ToList();
        var groups = await db.SupportGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, cancellationToken).ConfigureAwait(false);
        SurveyGroupResult Group(string key, Guid? id, LocalizedText? name, IReadOnlyCollection<SurveyResponse> items) =>
            new(key, id, name is null ? null : LocalizedTextDto.From(name), items.Count, Avg(items.Select(i => i.Score)), Avg(items.Select(i => i.Effort)));
        var months = new List<SurveyGroupResult>();
        for (var month = new DateTimeOffset(from.Year, from.Month, 1, 0, 0, 0, TimeSpan.Zero); month < to; month = month.AddMonths(1))
        {
            var next = month.AddMonths(1);
            months.Add(Group(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), null, null, [.. rows.Where(r => r.SubmittedAt >= month && r.SubmittedAt < next)]));
        }

        var scored = rows.Where(r => r.Score is not null).ToList();
        return new SurveyResults(
            survey.Id, from, to, rows.Count, Avg(rows.Select(r => r.Score)),
            scored.Count == 0 ? null : Math.Round((scored.Count(r => r.Score >= 9) - scored.Count(r => r.Score <= 6)) * 100.0 / scored.Count, 1),
            Avg(rows.Select(r => r.Effort)), questions,
            [.. rows.GroupBy(r => r.ServiceId).Select(g => Group(g.Key?.ToString() ?? "none", g.Key, g.Key is { } s ? services.GetValueOrDefault(s) : null, [.. g])).OrderByDescending(g => g.Responses).Take(20)],
            [.. rows.GroupBy(r => r.GroupId).Select(g => Group(g.Key?.ToString() ?? "none", g.Key, g.Key is { } s ? groups.GetValueOrDefault(s) : null, [.. g])).OrderByDescending(g => g.Responses).Take(20)],
            months);
    }

    private static double? Avg(IEnumerable<int?> values)
    {
        var list = values.OfType<int>().ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 2);
    }

    private static double? Number(JsonNode? value) =>
        value is JsonValue v && v.TryGetValue<double>(out var d) ? d : value is JsonValue s && double.TryParse(s.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;

    private static JsonObject Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
