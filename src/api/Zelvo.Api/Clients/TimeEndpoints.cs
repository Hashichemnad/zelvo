using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Clients;
using Zelvo.Data.Tickets;
using Zelvo.Tickets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Clients;

/// <summary>
/// Working time on tickets and tasks (module 30, task T3; decision 8 of the Phase 4 plan): entries by
/// date and minutes, a timer kept on the server, and Settings → Time tracking. People log their own
/// time on tickets they may see and change it within the tenant's number of days; team leads change
/// their groups' entries at any time. Requesters never see time. Audited.
/// </summary>
internal static class TimeEndpoints
{
    /// <summary>Settings → Time tracking.</summary>
    public static SettingDefinition<TimeSettingsValue> Settings { get; } =
        new(TimeSettingsValue.Key, TimeSettingsValue.Default, Permissions.SettingsManage, v => v.IsValid());

    public static RouteGroupBuilder MapTimeEndpoints(this RouteGroupBuilder group)
    {
        var entries = group.MapGroup("/time-entries").WithTags("Time tracking").RequireTenant().RequirePerson();
        entries.RequirePermission(Permissions.TimeLog);
        entries.MapGet("/", ListAsync).WithName("ListTimeEntries")
            .WithSummary("Time entries, newest day first, with the totals of the whole selection: the caller's own, those of the members of groups they lead, and everyone's with reports.all. Filters: from, to, person, ticket. Needs time.log.")
            .Produces<TimeEntriesResponse>();
        entries.MapPost("/", CreateAsync).WithName("AddTimeEntry")
            .WithSummary("Log the caller's own time on a ticket they may see, or on one of its tasks: date (today by default, not in the future and at most as many days back as Settings → Time tracking allows), minutes 1–1440, workType, billable (the kind of work's default when left out) and a note for staff. Needs time.log; audited.")
            .Produces<TimeEntryResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        entries.MapPatch("/{id:guid}", UpdateAsync).WithName("ChangeTimeEntry")
            .WithSummary("Change an entry (only what is sent; an empty note removes it): its author within the days Settings → Time tracking allows, team leads of the author's or the ticket's group at any time (409 time-locked otherwise). If-Match is checked. Audited.")
            .Produces<TimeEntryResponse>().ProducesValidationProblem();
        entries.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteTimeEntry")
            .WithSummary("Remove an entry; who may, as for changes. Audited.").Produces(StatusCodes.Status204NoContent);

        group.MapGet("/tickets/{id:guid}/time", TicketAsync).WithTags("Time tracking").RequireTenant().RequirePerson().RequirePermission(Permissions.TimeLog)
            .WithName("GetTicketTime").WithSummary("The time logged on a ticket of any record type the caller may see as staff, with totals. Needs time.log.").Produces<TicketTimeResponse>();

        var timer = group.MapGroup("/me/timer").WithTags("Time tracking").RequireTenant().RequirePerson();
        timer.RequirePermission(Permissions.TimeLog);
        timer.MapGet("/", TimerAsync).WithName("GetMyTimer").WithSummary("The caller's running timer; 204 when none runs.").Produces<TimerResponse>().Produces(StatusCodes.Status204NoContent);
        timer.MapPost("/", StartAsync).WithName("StartMyTimer")
            .WithSummary("Start the timer on a ticket, or one of its tasks. It runs on the server until it is stopped; one per person (409 timer-running).")
            .Produces<TimerResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        timer.MapPost("/stop", StopAsync).WithName("StopMyTimer")
            .WithSummary("Stop the timer and log its time on the day it was started: the minutes it ran, rounded up, or fewer when given (a timer left running). Audited.")
            .Produces<TimeEntryResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        timer.MapDelete("/", DiscardAsync).WithName("DiscardMyTimer").WithSummary("Stop the timer without logging time.").Produces(StatusCodes.Status204NoContent);

        var settings = group.MapGroup("/settings/time").WithTags("Settings").RequireTenant();
        settings.MapGet("/", GetSettingsAsync).WithName("GetTimeSettings")
            .WithSummary("Time tracking settings: for how many days people change their own time, and the kinds of work. Needs time.log.")
            .RequirePermission(Permissions.TimeLog).Produces<TimeSettingsValue>();
        settings.MapPut("/", UpdateSettingsAsync).WithName("UpdateTimeSettings")
            .WithSummary("Change the time tracking settings. Kinds of work with time logged can be made inactive but not removed. Needs settings.manage; audited.")
            .RequirePermission(Permissions.SettingsManage).Produces<TimeSettingsValue>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ListAsync(
        [AsParameters] PageQuery page, DateOnly? from, DateOnly? to, Guid? person, Guid? ticket, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time,
        CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        var query = db.TimeEntries.AsNoTracking();
        if (!user.Has(Permissions.ReportsAll))
        {
            var led = db.SupportGroupMembers.Where(m => m.UserId == me && m.IsLead).Select(m => m.GroupId);
            var members = db.SupportGroupMembers.Where(m => led.Contains(m.GroupId)).Select(m => m.UserId);
            query = query.Where(e => e.PersonId == me || members.Contains(e.PersonId));
        }

        query = query.Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to) && (person == null || e.PersonId == person) && (ticket == null || e.TicketId == ticket));
        var totals = await query.GroupBy(e => e.Billable).Select(g => new { g.Key, Minutes = g.Sum(e => e.Minutes), Count = g.Count() }).ToListAsync(cancellationToken);
        var rows = await query.OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt).ThenBy(e => e.Id).Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new TimeEntriesResponse(
            await ResponsesAsync(rows, db, user, settings, time, cancellationToken), page.Number, page.Size, totals.Sum(t => (long)t.Count),
            new TimeFigures(totals.Where(t => t.Key).Sum(t => t.Minutes), totals.Where(t => !t.Key).Sum(t => t.Minutes))));
    }

    internal static async Task<IResult> TicketAsync(Guid id, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await ReadableAsync(db, user, id, cancellationToken) is null)
        {
            return TicketNotFound();
        }

        var rows = await db.TimeEntries.AsNoTracking().Where(e => e.TicketId == id).OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt).Take(500).ToListAsync(cancellationToken);
        var totals = await db.TimeEntries.Where(e => e.TicketId == id).GroupBy(e => e.Billable).Select(g => new { g.Key, Minutes = g.Sum(e => e.Minutes) }).ToListAsync(cancellationToken);
        var tasks = await db.RequestTasks.AsNoTracking().Where(t => t.TicketId == id).OrderBy(t => t.Stage).ThenBy(t => t.Id).Take(100)
            .Select(t => new { t.Id, t.Name }).ToListAsync(cancellationToken);
        return TypedResults.Ok(new TicketTimeResponse(
            await ResponsesAsync(rows, db, user, settings, time, cancellationToken),
            new TimeFigures(totals.Where(t => t.Key).Sum(t => t.Minutes), totals.Where(t => !t.Key).Sum(t => t.Minutes)),
            [.. tasks.Select(t => new TimeTaskResponse(t.Id, LocalizedTextDto.From(t.Name)))]));
    }

    internal static async Task<IResult> CreateAsync(
        TimeEntryRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        if (request.TicketId is not { } ticketId || await ReadableAsync(db, user, ticketId, cancellationToken) is null)
        {
            return TicketNotFound();
        }

        var today = await TodayAsync(db, time, cancellationToken);
        var entry = new TimeEntry { TicketId = ticketId, PersonId = user.Account!.Id, Date = today, Minutes = 0, WorkType = string.Empty };
        var value = await settings.GetAsync(Settings, cancellationToken);
        if (await ApplyAsync(entry, request, isNew: true, value, today, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (entry.Date < today.AddDays(-value.EditDays))
        {
            return UserEndpoints.Validation("date", $"Time can be added for the last {value.EditDays} days.");
        }

        db.TimeEntries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        FormsCommon.SetETag(http, entry.Version);
        return TypedResults.Created($"/api/v1/time-entries/{entry.Id}", (await ResponsesAsync([entry], db, user, settings, time, cancellationToken))[0]);
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id, TimeEntryRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        var (entry, problem) = await EditableAsync(id, db, user, settings, time, cancellationToken);
        if (entry is null)
        {
            return problem!;
        }

        if (!FormsCommon.Matches(http, entry.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var today = await TodayAsync(db, time, cancellationToken);
        var value = await settings.GetAsync(Settings, cancellationToken);
        var before = entry.Date;
        if (await ApplyAsync(entry, request, isNew: false, value, today, db, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (entry.Date != before && entry.Date < today.AddDays(-value.EditDays) && !await LeadsAsync(entry, db, user, cancellationToken))
        {
            return UserEndpoints.Validation("date", $"Time can be moved to one of the last {value.EditDays} days.");
        }

        entry.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        FormsCommon.SetETag(http, entry.Version);
        return TypedResults.Ok((await ResponsesAsync([entry], db, user, settings, time, cancellationToken))[0]);
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        var (entry, problem) = await EditableAsync(id, db, user, settings, time, cancellationToken);
        if (entry is null)
        {
            return problem!;
        }

        db.TimeEntries.Remove(entry);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> TimerAsync(ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken) =>
        await RunningAsync(db, user, cancellationToken) is { } timer ? TypedResults.Ok(await TimerResponseAsync(timer, db, user, cancellationToken)) : TypedResults.NoContent();

    internal static async Task<IResult> StartAsync(StartTimerRequest request, ZelvoDbContext db, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        if (request.TicketId is not { } ticketId || await ReadableAsync(db, user, ticketId, cancellationToken) is null)
        {
            return TicketNotFound();
        }

        if (request.TaskId is { } task && !await db.RequestTasks.AnyAsync(t => t.Id == task && t.TicketId == ticketId, cancellationToken))
        {
            return UserEndpoints.Validation("taskId", "Choose a task of this ticket.");
        }

        var timer = new TimeTimer { PersonId = user.Account!.Id, TicketId = ticketId, TaskId = request.TaskId, StartedAt = time.GetUtcNow() };
        db.TimeTimers.Add(timer);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "timer-running", "Your timer is already running. Stop it first.");
        }

        return TypedResults.Created("/api/v1/me/timer", await TimerResponseAsync(timer, db, user, cancellationToken));
    }

    internal static async Task<IResult> StopAsync(
        StopTimerRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await RunningAsync(db, user, cancellationToken) is not { } timer)
        {
            return NoTimer();
        }

        if (await ReadableAsync(db, user, timer.TicketId, cancellationToken) is null)
        {
            return TicketNotFound();
        }

        var ran = (int)Math.Clamp(Math.Ceiling((time.GetUtcNow() - timer.StartedAt).TotalMinutes), 1, TimeEntry.MaxMinutes);
        // The person saw the time on their own clock, which may be a little ahead of the server's.
        if (request.Minutes is { } given && given > ran + 5)
        {
            return UserEndpoints.Validation("minutes", $"The timer ran for {ran} minutes; add longer time by hand.");
        }

        var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken);
        var entry = new TimeEntry
        {
            TicketId = timer.TicketId, PersonId = timer.PersonId, WorkType = string.Empty, Minutes = 0,
            Date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timer.StartedAt, zone).DateTime),
        };
        var value = await settings.GetAsync(Settings, cancellationToken);
        var fields = new TimeEntryRequest { TaskId = timer.TaskId, Minutes = Math.Min(request.Minutes ?? ran, ran), WorkType = request.WorkType, Billable = request.Billable, Note = request.Note };
        if (await ApplyAsync(entry, fields, isNew: true, value, await TodayAsync(db, time, cancellationToken), db, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.TimeTimers.Remove(timer);
        db.TimeEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Stopped twice at the same moment: the first one logged the time.
            return NoTimer();
        }

        FormsCommon.SetETag(http, entry.Version);
        return TypedResults.Created($"/api/v1/time-entries/{entry.Id}", (await ResponsesAsync([entry], db, user, settings, time, cancellationToken))[0]);
    }

    internal static async Task<IResult> DiscardAsync(ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        await db.TimeTimers.Where(t => t.PersonId == me).ExecuteDeleteAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<TimeSettingsValue>> GetSettingsAsync(TenantSettingsStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.GetAsync(Settings, cancellationToken));

    internal static async Task<Results<Ok<TimeSettingsValue>, ValidationProblem>> UpdateSettingsAsync(
        UpdateTimeSettingsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(Settings, cancellationToken);
        var value = new TimeSettingsValue(
            request.EditDays ?? current.EditDays,
            request.WorkTypes is null
                ? current.WorkTypes
                : [.. request.WorkTypes.Select(t => new WorkType(t.Key?.Trim() ?? "", new SettingText(Trim(t.Name?.En), Trim(t.Name?.Ar)), t.Billable ?? true, t.Active ?? true))]);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("workTypes",
                "Give 0–90 days, and 1–30 kinds of work with unique keys (lower-case letters, digits and hyphens) and names, at least one active.");
        }

        var removed = current.WorkTypes.Select(t => t.Key).Except(value.WorkTypes.Select(t => t.Key), StringComparer.Ordinal).ToList();
        if (await db.TimeEntries.Where(e => removed.Contains(e.WorkType)).Select(e => e.WorkType).FirstOrDefaultAsync(cancellationToken) is { } used)
        {
            return UserEndpoints.Validation("workTypes", $"Time is logged for '{used}'; make it inactive instead.");
        }

        await store.SetAsync(Settings, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(value);
    }

    // The ticket when the caller may see it as staff; row-level security keeps it to their clients.
    private static async Task<Ticket?> ReadableAsync(ZelvoDbContext db, CurrentUser user, Guid id, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        return ticket is not null && (await ReadPermissionsAsync(db, [ticket], cancellationToken)).TryGetValue(ticket.Id, out var permission) && user.Has(permission) ? ticket : null;
    }

    private static async Task<Dictionary<Guid, string>> ReadPermissionsAsync(ZelvoDbContext db, IReadOnlyList<Ticket> tickets, CancellationToken cancellationToken)
    {
        var typeIds = tickets.Select(t => t.RecordTypeId).OfType<Guid>().Distinct().ToList();
        var keys = typeIds.Count == 0 ? [] : await db.RecordTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Key, cancellationToken);
        return tickets.ToDictionary(t => t.Id, t => t.Type switch
        {
            TicketType.Incident => Permissions.IncidentsRead,
            TicketType.ServiceRequest => Permissions.RequestsRead,
            TicketType.Problem => Permissions.ProblemsRead,
            TicketType.Change => Permissions.ChangesRead,
            TicketType.Custom => RecordPermissions.Read(t.RecordTypeId is { } type ? keys.GetValueOrDefault(type) ?? string.Empty : string.Empty),
            _ => Permissions.VoiceRead,
        });
    }

    private static async Task<(TimeEntry? Entry, IResult? Problem)> EditableAsync(
        Guid id, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        var entry = await db.TimeEntries.SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (entry is null || await ReadableAsync(db, user, entry.TicketId, cancellationToken) is null)
        {
            return (null, ApiProblem.Create(StatusCodes.Status404NotFound, "time-entry-not-found", "There is no such time entry, or you cannot see it."));
        }

        var days = (await settings.GetAsync(Settings, cancellationToken)).EditDays;
        var own = entry.PersonId == user.Account!.Id;
        if ((own && entry.Date >= (await TodayAsync(db, time, cancellationToken)).AddDays(-days)) || await LeadsAsync(entry, db, user, cancellationToken))
        {
            return (entry, null);
        }

        return (null, own
            ? ApiProblem.Create(StatusCodes.Status409Conflict, "time-locked", $"You can change your time for {days} days; after that a team lead of your group can.")
            : ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Only the person who logged the time and their team leads change it."));
    }

    // A team lead of a group the author is in, or of the ticket's group.
    private static Task<bool> LeadsAsync(TimeEntry entry, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        return db.SupportGroupMembers.AnyAsync(m => m.UserId == me && m.IsLead
            && (db.SupportGroupMembers.Any(o => o.GroupId == m.GroupId && o.UserId == entry.PersonId) || db.Tickets.Any(t => t.Id == entry.TicketId && t.GroupId == m.GroupId)), cancellationToken);
    }

    private static async Task<IResult?> ApplyAsync(
        TimeEntry entry, TimeEntryRequest request, bool isNew, TimeSettingsValue settings, DateOnly today, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var minutes = request.Minutes ?? entry.Minutes;
        if (minutes is < 1 or > TimeEntry.MaxMinutes)
        {
            return UserEndpoints.Validation("minutes", $"Give 1 to {TimeEntry.MaxMinutes} minutes.");
        }

        var date = request.Date ?? entry.Date;
        if (date > today)
        {
            return UserEndpoints.Validation("date", "Time cannot be logged for a day to come.");
        }

        var key = request.WorkType ?? entry.WorkType;
        var workType = settings.WorkTypes.FirstOrDefault(t => t.Key == key);
        if (workType is null || (!workType.Active && key != entry.WorkType))
        {
            return UserEndpoints.Validation("workType", "Choose a kind of work from Settings → Time tracking.");
        }

        if (request.TaskId is { } task)
        {
            if (!await db.RequestTasks.AnyAsync(t => t.Id == task && t.TicketId == entry.TicketId, cancellationToken))
            {
                return UserEndpoints.Validation("taskId", "Choose a task of this ticket.");
            }

            entry.TaskId = task;
        }

        entry.Minutes = minutes;
        entry.Date = date;
        entry.WorkType = key;
        entry.Billable = request.Billable ?? (isNew ? workType.Billable : entry.Billable);
        entry.Note = request.Note is null ? entry.Note : Trim(request.Note);
        return null;
    }

    private static async Task<List<TimeEntryResponse>> ResponsesAsync(
        List<TimeEntry> entries, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, TimeProvider time, CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var me = user.Account!.Id;
        var value = await settings.GetAsync(Settings, cancellationToken);
        var locked = (await TodayAsync(db, time, cancellationToken)).AddDays(-value.EditDays);
        var ticketIds = entries.Select(e => e.TicketId).Distinct().ToList();
        var tickets = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);
        var permissions = await ReadPermissionsAsync(db, [.. tickets.Values], cancellationToken);
        var typeKeys = await db.RecordTypes.AsNoTracking().Where(t => db.Tickets.Any(x => ticketIds.Contains(x.Id) && x.RecordTypeId == t.Id)).ToDictionaryAsync(t => t.Id, t => t.Key, cancellationToken);
        var taskIds = entries.Select(e => e.TaskId).OfType<Guid>().Distinct().ToList();
        var tasks = await db.RequestTasks.AsNoTracking().Where(t => taskIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
        var personIds = entries.Select(e => e.PersonId).Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => personIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? string.Empty, cancellationToken);
        var led = await db.SupportGroupMembers.Where(m => m.UserId == me && m.IsLead).Select(m => m.GroupId).ToListAsync(cancellationToken);
        var members = led.Count == 0 ? [] : await db.SupportGroupMembers.Where(m => led.Contains(m.GroupId) && personIds.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(cancellationToken);
        return [.. entries.Select(e =>
        {
            var ticket = tickets[e.TicketId];
            var readable = user.Has(permissions[ticket.Id]);
            return new TimeEntryResponse(e.Id,
                new TimeTicketResponse(ticket.Id, ticket.Number, ticket.Type, ticket.RecordTypeId is { } type ? typeKeys.GetValueOrDefault(type) : null, readable ? ticket.Title : null, ticket.ClientId),
                e.TaskId is { } task && tasks.TryGetValue(task, out var name) ? new TimeTaskResponse(task, LocalizedTextDto.From(name)) : null,
                new TimePersonResponse(e.PersonId, people.GetValueOrDefault(e.PersonId) ?? string.Empty), e.Date, e.Minutes, e.Billable, e.WorkType,
                value.WorkTypes.FirstOrDefault(w => w.Key == e.WorkType)?.Name, readable ? e.Note : null,
                readable && ((e.PersonId == me && e.Date >= locked) || members.Contains(e.PersonId) || (ticket.GroupId is { } group && led.Contains(group))),
                e.CreatedAt, e.UpdatedAt, $"\"{e.Version}\"");
        })];
    }

    private static Task<TimeTimer?> RunningAsync(ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        return db.TimeTimers.SingleOrDefaultAsync(t => t.PersonId == me, cancellationToken);
    }

    private static async Task<TimerResponse> TimerResponseAsync(TimeTimer timer, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == timer.TicketId, cancellationToken);
        var permission = (await ReadPermissionsAsync(db, [ticket], cancellationToken))[ticket.Id];
        var key = ticket.RecordTypeId is { } type ? await db.RecordTypes.Where(t => t.Id == type).Select(t => t.Key).FirstOrDefaultAsync(cancellationToken) : null;
        var task = timer.TaskId is { } id ? await db.RequestTasks.AsNoTracking().Where(t => t.Id == id).Select(t => t.Name).FirstOrDefaultAsync(cancellationToken) : null;
        return new TimerResponse(new TimeTicketResponse(ticket.Id, ticket.Number, ticket.Type, key, user.Has(permission) ? ticket.Title : null, ticket.ClientId),
            task is null ? null : new TimeTaskResponse(timer.TaskId!.Value, LocalizedTextDto.From(task)), timer.StartedAt);
    }

    private static async Task<DateOnly> TodayAsync(ZelvoDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), await new ReportBuilder(db).TimeZoneAsync(cancellationToken)).DateTime);

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static IResult TicketNotFound() => ApiProblem.Create(StatusCodes.Status404NotFound, "ticket-not-found", "There is no such ticket, or you cannot see it.");

    private static IResult NoTimer() => ApiProblem.Create(StatusCodes.Status409Conflict, "timer-not-running", "No timer is running.");
}

/// <summary>Time to log or change; changes keep what is left out.</summary>
public sealed class TimeEntryRequest
{
    /// <summary>The ticket (new entries).</summary>
    public Guid? TicketId { get; init; }

    /// <summary>One of the ticket's tasks.</summary>
    public Guid? TaskId { get; init; }

    /// <summary>The day.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>1–1440.</summary>
    public int? Minutes { get; init; }

    /// <summary>Whether it is billable.</summary>
    public bool? Billable { get; init; }

    /// <summary>Key of the kind of work.</summary>
    [StringLength(TimeEntry.WorkTypeMaxLength)]
    public string? WorkType { get; init; }

    /// <summary>What was done, for staff.</summary>
    [StringLength(TimeEntry.NoteMaxLength)]
    public string? Note { get; init; }
}

/// <summary>What to time.</summary>
public sealed class StartTimerRequest
{
    /// <summary>The ticket.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>One of its tasks.</summary>
    public Guid? TaskId { get; init; }
}

/// <summary>How to log the timer's time.</summary>
public sealed class StopTimerRequest
{
    /// <summary>Fewer minutes than it ran.</summary>
    public int? Minutes { get; init; }

    /// <summary>Whether it is billable.</summary>
    public bool? Billable { get; init; }

    /// <summary>Key of the kind of work.</summary>
    [StringLength(TimeEntry.WorkTypeMaxLength)]
    public string? WorkType { get; init; }

    /// <summary>What was done, for staff.</summary>
    [StringLength(TimeEntry.NoteMaxLength)]
    public string? Note { get; init; }
}

/// <summary>Changes to Settings → Time tracking.</summary>
public sealed class UpdateTimeSettingsRequest
{
    /// <summary>0–90 days.</summary>
    public int? EditDays { get; init; }

    /// <summary>The complete list of kinds of work, in order.</summary>
    [MaxLength(TimeSettingsValue.MaxWorkTypes)]
    public IReadOnlyList<WorkTypeRequest>? WorkTypes { get; init; }
}

/// <summary>A kind of work.</summary>
/// <param name="Key">Key; never changes once used.</param>
/// <param name="Name">Name.</param>
/// <param name="Billable">Whether new entries start as billable.</param>
/// <param name="Active">Whether it can be chosen.</param>
public sealed record WorkTypeRequest(string? Key, SettingText? Name, bool? Billable, bool? Active);

/// <summary>The ticket of an entry; the title only for people who may see it.</summary>
internal sealed record TimeTicketResponse(Guid Id, string Number, TicketType Type, string? RecordType, string? Title, Guid? ClientId);

/// <summary>A task.</summary>
internal sealed record TimeTaskResponse(Guid Id, LocalizedTextDto Name);

/// <summary>Who worked.</summary>
internal sealed record TimePersonResponse(Guid Id, string Name);

/// <summary>A time entry.</summary>
internal sealed record TimeEntryResponse(
    Guid Id, TimeTicketResponse Ticket, TimeTaskResponse? Task, TimePersonResponse Person, DateOnly Date, int Minutes, bool Billable, string WorkType,
    SettingText? WorkTypeName, string? Note, bool CanEdit, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Etag);

/// <summary>A page of entries and the totals of all of them.</summary>
internal sealed record TimeEntriesResponse(IReadOnlyList<TimeEntryResponse> Items, int Page, int PageSize, long TotalCount, TimeFigures Total);

/// <summary>A ticket's time, and its tasks to log time for.</summary>
internal sealed record TicketTimeResponse(IReadOnlyList<TimeEntryResponse> Items, TimeFigures Total, IReadOnlyList<TimeTaskResponse> Tasks);

/// <summary>The running timer.</summary>
internal sealed record TimerResponse(TimeTicketResponse Ticket, TimeTaskResponse? Task, DateTimeOffset StartedAt);
