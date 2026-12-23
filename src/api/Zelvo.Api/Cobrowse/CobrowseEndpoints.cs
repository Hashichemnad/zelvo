using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Recording;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Channels;
using Zelvo.Data.Cobrowse;
using Zelvo.Data.Live;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Cobrowse;

/// <summary>
/// Co-browse of the Zelvo portal (module 31, task S2; decisions 16–18 of the Phase 4 plan). An agent
/// holding <c>cobrowse.use</c> asks from a ticket or chat of the requester, or enters the six-digit
/// code the requester got from "Get help". The requester accepts in the portal; their portal tab is
/// then mirrored as its document (rrweb), masked in their browser, and relayed through Zelvo:
/// batches by POST from the requester, read by the agent after a live-channel signal (Server-Sent
/// Events or long polling, no WebSockets). The agent views and highlights; clicks and typing need a
/// second consent and are carried out by the requester's page itself. Nothing of the page is kept
/// after the session: its relayed batches are deleted when it ends; the audit log records the
/// request, consent, control and end, and the agent may add a note.
/// </summary>
internal static class CobrowseEndpoints
{
    /// <summary>How long a request or a "Get help" code waits (decision 18 of the plan: 10 minutes).</summary>
    public static readonly TimeSpan WaitFor = TimeSpan.FromMinutes(10);

    /// <summary>A session with no batch, command or answer for this long ends (30 minutes).</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(30);

    /// <summary>Most rrweb events in one batch.</summary>
    public const int MaxEventsPerBatch = 1000;

    /// <summary>Wrong codes an agent may enter in <see cref="CodeWindow"/>.</summary>
    public const int MaxCodeTries = 5;

    /// <summary>The window for <see cref="MaxCodeTries"/>.</summary>
    public static readonly TimeSpan CodeWindow = TimeSpan.FromMinutes(10);

    /// <summary>Most characters an agent may type in one request.</summary>
    public const int MaxTypedText = 500;

    private static readonly string[] CommandKinds = ["highlight", "pointer", "click", "type", "scroll", "snapshot"];

    public static RouteGroupBuilder MapCobrowseEndpoints(this RouteGroupBuilder group)
    {
        var agent = group.MapGroup("/cobrowse/sessions").WithTags("Recording and co-browse").RequireTenant().RequirePerson().RequirePermission(Permissions.CobrowseUse);
        agent.MapPost("/", StartAsync).WithName("StartCobrowse")
            .WithSummary("Ask a requester to co-browse their portal tab: from a ticket (ticketId; the agent may read it, and its requester is the one asked) or a live chat the agent handles (chatSessionId; the visitor must be signed in), or join the requester's \"Get help\" code (code, six digits, 10 minutes; 5 wrong codes in 10 minutes answer 429). The requester then accepts or declines in the portal. 409 cobrowse-off, cobrowse-busy (the requester has another session), own-ticket. Audited.")
            .Produces<CobrowseSessionResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        agent.MapGet("/{id:guid}", GetAsync).WithName("GetCobrowse")
            .WithSummary("A co-browse session: state, control, requester, agent, ticket or chat, times and the note. The agent's own, or any with cobrowse.review.")
            .Produces<CobrowseSessionResponse>();
        agent.MapGet("/{id:guid}/events", AgentEventsAsync).WithName("GetCobrowseEvents")
            .WithSummary("The requester's mirrored batches after a sequence (after), oldest first, while the session runs: each with the page's rrweb events, its path and whether it is masked. A new full snapshot replaces the batches before it, so a viewer that joins late starts from the snapshot. Only the session's agent.")
            .Produces<CobrowseEventsResponse>();
        agent.MapPost("/{id:guid}/commands", CommandAsync).WithName("SendCobrowseCommand")
            .WithSummary("Send the requester's page a highlight (nodeId), a pointer (x and y from 0 to 1), a request for a new snapshot, or, only while control is granted, a click (nodeId), typing (nodeId, text) or scrolling (x, y). The requester's page carries clicks and typing out itself and refuses masked fields, sign-in, payment and privacy pages and form submission. Only the session's agent; 409 control-not-granted.")
            .Produces<CobrowseCommandResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();
        agent.MapPost("/{id:guid}/control", AskControlAsync).WithName("AskCobrowseControl")
            .WithSummary("Ask the requester for control (decision 18: a second, separate consent they can withdraw). Only the session's agent; audited.")
            .Produces<CobrowseSessionResponse>();
        agent.MapPost("/{id:guid}/end", AgentEndAsync).WithName("EndCobrowseAsAgent")
            .WithSummary("End the session; its relayed batches are deleted. Only the session's agent; audited.")
            .Produces<CobrowseSessionResponse>();
        agent.MapPut("/{id:guid}/note", NoteAsync).WithName("SetCobrowseNote")
            .WithSummary("The agent's note about the session (up to 2,000 characters), the only content kept (decision 18). Only the session's agent; audited.")
            .Produces<CobrowseSessionResponse>().ProducesValidationProblem();
        group.MapGet("/cobrowse/sessions", ListAsync).WithTags("Recording and co-browse").WithName("ListCobrowse").RequireTenant().RequirePerson()
            .RequirePermission(Permissions.CobrowseUse)
            .WithSummary("Co-browse sessions, newest first (at most 200): the caller's own with cobrowse.use, every session of the tenant with cobrowse.review (team leads). Filter open=true for those not over.")
            .Produces<IReadOnlyList<CobrowseSessionResponse>>();

        var me = group.MapGroup("/me/cobrowse").WithTags("Recording and co-browse").RequireTenant().RequirePerson();
        me.MapGet("/", MineAsync).WithName("GetMyCobrowse")
            .WithSummary("The signed-in person's co-browse session that is not over (waiting for an agent, asked, or running), with who asks; 204 when there is none.")
            .Produces<CobrowseSessionResponse>().Produces(StatusCodes.Status204NoContent);
        me.MapPost("/code", CodeAsync).WithName("StartCobrowseCode")
            .WithSummary("\"Get help\": a six-digit code to read to the service desk, valid 10 minutes (only its hash is kept). A code waiting already is replaced. 409 cobrowse-off, cobrowse-busy. Audited.")
            .Produces<CobrowseCodeResponse>(StatusCodes.Status201Created);
        me.MapPost("/{id:guid}/accept", AcceptAsync).WithName("AcceptCobrowse")
            .WithSummary("Accept the agent's request: the portal tab is mirrored from now on. Audited.").Produces<CobrowseSessionResponse>();
        me.MapPost("/{id:guid}/decline", DeclineAsync).WithName("DeclineCobrowse")
            .WithSummary("Decline the agent's request (or withdraw a waiting code). Audited.").Produces<CobrowseSessionResponse>();
        me.MapPut("/{id:guid}/control", ControlAsync).WithName("SetCobrowseControl")
            .WithSummary("Grant the control the agent asked for (granted=true) or refuse or withdraw it (false) at any time. Audited.").Produces<CobrowseSessionResponse>();
        me.MapPost("/{id:guid}/end", RequesterEndAsync).WithName("EndCobrowse")
            .WithSummary("Stop the session (reason Requester, or LeftPortal when the page leaves the portal); its relayed batches are deleted. Audited.")
            .Produces<CobrowseSessionResponse>();
        me.MapPost("/{id:guid}/events", RequesterEventsAsync).WithName("SendCobrowseEvents")
            .WithSummary("A batch of the page's rrweb events (at most 1,000, 2 MB), its path and whether the page is masked (snapshot=true for a new full snapshot, which replaces the earlier batches). Answers the agent's commands after the sequence given (after) and the session's state. Only while the session runs.")
            .Produces<CobrowseCommandsResponse>().ProducesValidationProblem();
        me.MapGet("/{id:guid}/commands", RequesterCommandsAsync).WithName("GetCobrowseCommands")
            .WithSummary("The agent's commands after a sequence (after) and the session's state.").Produces<CobrowseCommandsResponse>();
        return group;
    }

    // ---------- the agent ----------

    internal static async Task<IResult> StartAsync(StartCobrowseRequest request, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit,
        ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(RecordingSettings.Value, cancellationToken)).CobrowseEnabled)
        {
            return Off();
        }

        var given = (request.TicketId is not null ? 1 : 0) + (request.ChatSessionId is not null ? 1 : 0) + (string.IsNullOrWhiteSpace(request.Code) ? 0 : 1);
        if (given != 1)
        {
            return UserEndpoints.Validation("ticketId", "Give one of ticketId, chatSessionId or code.");
        }

        var me = user.Account!;
        var now = time.GetUtcNow();
        await EndExpiredAsync(db, audit, now, cancellationToken);
        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            return await JoinCodeAsync(request.Code.Trim(), db, me.Id, audit, tenant, now, cancellationToken);
        }

        Guid requesterId;
        Guid? ticketId = null, chatId = null;
        string? reference;
        if (request.TicketId is { } tid)
        {
            var ticket = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tid, cancellationToken);
            if (ticket is null || ReadPermission(ticket.Type) is not { } permission || !user.Has(permission))
            {
                return ApiProblem.Create(StatusCodes.Status404NotFound, "not-found", "No ticket with this id that you may see.");
            }

            requesterId = ticket.RequesterId;
            ticketId = ticket.Id;
            reference = ticket.Number;
        }
        else
        {
            var chat = await db.ChatSessions.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.ChatSessionId, cancellationToken);
            if (chat is null || chat.AgentId != me.Id || chat.State != ChatState.Active)
            {
                return ApiProblem.Create(StatusCodes.Status404NotFound, "not-found", "No active chat of yours with this id.");
            }

            if (chat.VisitorUserId is not { } visitor)
            {
                return ApiProblem.Create(StatusCodes.Status409Conflict, "visitor-not-signed-in", "Co-browse is for people signed in to the portal; ask the visitor to sign in first.");
            }

            requesterId = visitor;
            chatId = chat.Id;
            reference = null;
        }

        if (requesterId == me.Id)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "own-ticket", "You cannot co-browse your own portal.");
        }

        if (await db.CobrowseSessions.AnyAsync(s => s.RequesterId == requesterId && s.State != CobrowseState.Ended, cancellationToken))
        {
            return Busy();
        }

        var session = new CobrowseSession
        {
            RequesterId = requesterId,
            AgentId = me.Id,
            TicketId = ticketId,
            ChatSessionId = chatId,
            State = CobrowseState.Requested,
            ExpiresAt = now + WaitFor,
            CreatedAt = now,
            LastActivityAt = now,
        };
        db.CobrowseSessions.Add(session);
        audit.Add(AuditCategory.Create, "cobrowse.requested", "cobrowse", session.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["requesterId"] = requesterId.ToString(), ["ticket"] = reference, ["chatSessionId"] = chatId?.ToString(),
        });
        await SaveAndTellAsync(db, tenant, session, cancellationToken);
        return TypedResults.Created($"/api/v1/cobrowse/sessions/{session.Id}", await ResponseAsync(db, session, cancellationToken));
    }

    private static async Task<IResult> JoinCodeAsync(string code, ZelvoDbContext db, Guid me, IAuditLog audit, ITenantContext tenant, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - CodeWindow;
        var mine = me.ToString();
        var failures = await db.AuditEvents.CountAsync(a => a.Action == "cobrowse.code-failed" && a.EntityType == "user" && a.EntityId == mine && a.OccurredAt > since, cancellationToken);
        if (failures >= MaxCodeTries)
        {
            return ApiProblem.Create(StatusCodes.Status429TooManyRequests, "cobrowse-code-tries", "Too many wrong codes. Try again in a few minutes.");
        }

        var hash = CodeHash(code);
        var session = code.Length == 6 && code.All(char.IsAsciiDigit)
            ? await db.CobrowseSessions.SingleOrDefaultAsync(s => s.State == CobrowseState.WaitingForAgent && s.CodeHash == hash && s.ExpiresAt > now, cancellationToken)
            : null;
        if (session is null || session.RequesterId == me)
        {
            await audit.RecordAsync(AuditCategory.Security, "cobrowse.code-failed", "user", mine, cancellationToken: cancellationToken);
            return ApiProblem.Create(StatusCodes.Status404NotFound, "cobrowse-code-unknown", "No one is waiting with this code. Check it with the requester; codes work for 10 minutes.");
        }

        session.AgentId = me;
        session.CodeHash = null;
        session.State = CobrowseState.Requested;
        session.ExpiresAt = now + WaitFor;
        session.LastActivityAt = now;
        audit.Add(AuditCategory.Change, "cobrowse.joined", "cobrowse", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["requesterId"] = session.RequesterId.ToString() });
        await SaveAndTellAsync(db, tenant, session, cancellationToken);
        return TypedResults.Created($"/api/v1/cobrowse/sessions/{session.Id}", await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> GetAsync(Guid id, ZelvoDbContext db, IAuditLog audit, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        await EndExpiredAsync(db, audit, time.GetUtcNow(), cancellationToken);
        var session = await db.CobrowseSessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        return session is null || (session.AgentId != user.Account!.Id && !user.Has(Permissions.CobrowseReview))
            ? NotFound()
            : TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, IAuditLog audit, CurrentUser user, TimeProvider time, bool? open, CancellationToken cancellationToken)
    {
        await EndExpiredAsync(db, audit, time.GetUtcNow(), cancellationToken);
        var me = user.Account!.Id;
        var query = db.CobrowseSessions.AsNoTracking();
        if (!user.Has(Permissions.CobrowseReview))
        {
            query = query.Where(s => s.AgentId == me);
        }

        if (open == true)
        {
            query = query.Where(s => s.State != CobrowseState.Ended);
        }

        var sessions = await query.OrderByDescending(s => s.CreatedAt).Take(200).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(db, sessions, cancellationToken));
    }

    internal static async Task<IResult> AgentEventsAsync(Guid id, long? after, ZelvoDbContext db, IAuditLog audit, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await EndExpiredAsync(db, audit, now, cancellationToken);
        var session = await db.CobrowseSessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id && s.AgentId == user.Account!.Id, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        var from = after ?? 0;
        var rows = session.State == CobrowseState.Active
            ? await db.CobrowseEvents.AsNoTracking().Where(e => e.SessionId == id && e.Direction == CobrowseDirection.ToAgent && e.Sequence > from)
                .OrderBy(e => e.Sequence).Take(200).Select(e => new { e.Sequence, e.Payload }).ToListAsync(cancellationToken)
            : [];
        return TypedResults.Ok(new CobrowseEventsResponse(session.State, session.Control, rows.Select(r => new CobrowseBatch(r.Sequence, JsonNode.Parse(r.Payload))).ToList()));
    }

    internal static async Task<IResult> CommandAsync(Guid id, CobrowseCommand command, ZelvoDbContext db, IAuditLog audit, CurrentUser user, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await RunningForAgentAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Active)
        {
            return NotRunning();
        }

        if (!CommandKinds.Contains(command.Kind, StringComparer.Ordinal))
        {
            return UserEndpoints.Validation("kind", "Use highlight, pointer, click, type, scroll or snapshot.");
        }

        if (command.Kind is "click" or "type" or "scroll" && session.Control != CobrowseControl.Granted)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "control-not-granted", "The requester has not allowed control.");
        }

        if (command.Kind is "highlight" or "click" or "type" && command.NodeId is not > 0)
        {
            return UserEndpoints.Validation("nodeId", "Name the element.");
        }

        if (command.Kind is "pointer" && (command.X is not (>= 0 and <= 1) || command.Y is not (>= 0 and <= 1)))
        {
            return UserEndpoints.Validation("x", "The pointer's x and y are from 0 to 1.");
        }

        if (command.Kind is "type" && (command.Text is null || command.Text.Length > MaxTypedText))
        {
            return UserEndpoints.Validation("text", $"Type at most {MaxTypedText} characters at a time.");
        }

        var payload = JsonSerializer.Serialize(new { kind = command.Kind, nodeId = command.NodeId, x = command.X, y = command.Y, text = command.Kind == "type" ? command.Text : null }, Json);
        var sequence = ++session.LastSequence;
        session.LastActivityAt = now;
        db.CobrowseEvents.Add(new CobrowseEvent { SessionId = session.Id, Sequence = sequence, Direction = CobrowseDirection.ToRequester, Payload = payload, CreatedAt = now });
        await db.SaveChangesAsync(cancellationToken);
        await LiveEvent.NotifyAsync(db, [LiveEvent.CobrowseChanged(tenant.TenantId!.Value, session.RequesterId)], cancellationToken);
        return TypedResults.Accepted((string?)null, new CobrowseCommandResponse(sequence));
    }

    internal static async Task<IResult> AskControlAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await RunningForAgentAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Active)
        {
            return NotRunning();
        }

        if (session.Control == CobrowseControl.None)
        {
            session.Control = CobrowseControl.Requested;
            session.LastActivityAt = now;
            audit.Add(AuditCategory.Change, "cobrowse.control-requested", "cobrowse", session.Id.ToString());
            await SaveAndTellAsync(db, tenant, session, cancellationToken);
        }

        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> AgentEndAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await db.CobrowseSessions.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == user.Account!.Id, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Ended)
        {
            await EndAsync(db, audit, session, CobrowseEndReason.Agent, now, cancellationToken);
            await SaveAndTellAsync(db, tenant, session, cancellationToken);
        }

        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> NoteAsync(Guid id, CobrowseNoteRequest request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var session = await db.CobrowseSessions.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == user.Account!.Id, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > CobrowseSession.NoteMaxLength })
        {
            return UserEndpoints.Validation("note", $"Write at most {CobrowseSession.NoteMaxLength} characters.");
        }

        session.AgentNote = note;
        audit.Add(AuditCategory.Change, "cobrowse.note", "cobrowse", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["length"] = note?.Length ?? 0 });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    // ---------- the requester ----------

    internal static async Task<IResult> MineAsync(ZelvoDbContext db, IAuditLog audit, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        await EndExpiredAsync(db, audit, time.GetUtcNow(), cancellationToken);
        var me = user.Account!.Id;
        var session = await db.CobrowseSessions.AsNoTracking().Where(s => s.RequesterId == me && s.State != CobrowseState.Ended)
            .OrderByDescending(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        return session is null ? TypedResults.NoContent() : TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> CodeAsync(ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(RecordingSettings.Value, cancellationToken)).CobrowseEnabled)
        {
            return Off();
        }

        var now = time.GetUtcNow();
        await EndExpiredAsync(db, audit, now, cancellationToken);
        var me = user.Account!.Id;
        var open = await db.CobrowseSessions.Where(s => s.RequesterId == me && s.State != CobrowseState.Ended).ToListAsync(cancellationToken);
        if (open.Any(s => s.State != CobrowseState.WaitingForAgent))
        {
            return Busy();
        }

        foreach (var waiting in open)
        {
            await EndAsync(db, audit, waiting, CobrowseEndReason.Requester, now, cancellationToken);
        }

        // A new code until it differs from the codes waiting in the tenant (a unique index keeps them apart).
        string code;
        string hash;
        do
        {
            code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            hash = CodeHash(code);
        }
        while (await db.CobrowseSessions.AnyAsync(s => s.State == CobrowseState.WaitingForAgent && s.CodeHash == hash, cancellationToken));

        var session = new CobrowseSession
        {
            RequesterId = me,
            State = CobrowseState.WaitingForAgent,
            CodeHash = hash,
            ExpiresAt = now + WaitFor,
            CreatedAt = now,
            LastActivityAt = now,
        };
        db.CobrowseSessions.Add(session);
        audit.Add(AuditCategory.Create, "cobrowse.code-created", "cobrowse", session.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/me/cobrowse", new CobrowseCodeResponse(session.Id, code, session.ExpiresAt!.Value));
    }

    internal static async Task<IResult> AcceptAsync(Guid id, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await MineOpenAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Requested)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "not-requested", "No agent is asking to co-browse now.");
        }

        if (!(await settings.GetAsync(RecordingSettings.Value, cancellationToken)).CobrowseEnabled)
        {
            return Off();
        }

        session.State = CobrowseState.Active;
        session.AcceptedAt = now;
        session.ExpiresAt = null;
        session.LastActivityAt = now;
        audit.Add(AuditCategory.Change, "cobrowse.accepted", "cobrowse", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["agentId"] = session.AgentId?.ToString() });
        await SaveAndTellAsync(db, tenant, session, cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> DeclineAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await MineOpenAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State == CobrowseState.Active)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "already-accepted", "The session runs; stop it instead.");
        }

        await EndAsync(db, audit, session, session.State == CobrowseState.WaitingForAgent ? CobrowseEndReason.Requester : CobrowseEndReason.Declined, now, cancellationToken);
        await SaveAndTellAsync(db, tenant, session, cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> ControlAsync(Guid id, CobrowseControlRequest request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await MineOpenAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Active)
        {
            return NotRunning();
        }

        if (request.Granted)
        {
            if (session.Control != CobrowseControl.Requested)
            {
                return ApiProblem.Create(StatusCodes.Status409Conflict, "control-not-requested", "The agent has not asked for control.");
            }

            session.Control = CobrowseControl.Granted;
            audit.Add(AuditCategory.Security, "cobrowse.control-granted", "cobrowse", session.Id.ToString());
        }
        else if (session.Control != CobrowseControl.None)
        {
            audit.Add(AuditCategory.Security, session.Control == CobrowseControl.Granted ? "cobrowse.control-withdrawn" : "cobrowse.control-refused", "cobrowse", session.Id.ToString());
            session.Control = CobrowseControl.None;
        }

        session.LastActivityAt = now;
        await SaveAndTellAsync(db, tenant, session, cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> RequesterEndAsync(Guid id, CobrowseEndRequest? request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ITenantContext tenant, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await db.CobrowseSessions.SingleOrDefaultAsync(s => s.Id == id && s.RequesterId == user.Account!.Id, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Ended)
        {
            await EndAsync(db, audit, session, request?.LeftPortal == true ? CobrowseEndReason.LeftPortal : CobrowseEndReason.Requester, now, cancellationToken);
            await SaveAndTellAsync(db, tenant, session, cancellationToken);
        }

        return TypedResults.Ok(await ResponseAsync(db, session, cancellationToken));
    }

    internal static async Task<IResult> RequesterEventsAsync(Guid id, CobrowseBatchRequest request, long? after, ZelvoDbContext db, IAuditLog audit, CurrentUser user, ITenantContext tenant,
        TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await MineOpenAsync(db, audit, user, id, now, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        if (session.State != CobrowseState.Active)
        {
            return TypedResults.Ok(await CommandsAsync(db, session, after, cancellationToken));
        }

        if (request.Events is not { } events || events.Count > MaxEventsPerBatch || (request.Path is { } path && (path.Length > 500 || !path.StartsWith('/'))))
        {
            return UserEndpoints.Validation("events", $"Send up to {MaxEventsPerBatch} events and the page's path.");
        }

        var payload = JsonSerializer.Serialize(new { events, path = request.Path, masked = request.Masked, snapshot = request.Snapshot }, Json);
        if (payload.Length > CobrowseEvent.PayloadMaxLength)
        {
            return ApiProblem.Create(StatusCodes.Status413PayloadTooLarge, "batch-too-large", "Send smaller batches.");
        }

        if (request.Snapshot)
        {
            // A new full snapshot: the agent starts from it, so the earlier batches go.
            await db.CobrowseEvents.Where(e => e.SessionId == session.Id && e.Direction == CobrowseDirection.ToAgent).ExecuteDeleteAsync(cancellationToken);
        }

        session.LastSequence++;
        session.LastActivityAt = now;
        if (events.Count > 0 || request.Snapshot || request.Masked)
        {
            db.CobrowseEvents.Add(new CobrowseEvent { SessionId = session.Id, Sequence = session.LastSequence, Direction = CobrowseDirection.ToAgent, Payload = payload, CreatedAt = now });
        }

        await db.SaveChangesAsync(cancellationToken);
        if (session.AgentId is { } agent)
        {
            await LiveEvent.NotifyAsync(db, [LiveEvent.CobrowseChanged(tenant.TenantId!.Value, agent)], cancellationToken);
        }

        return TypedResults.Ok(await CommandsAsync(db, session, after, cancellationToken));
    }

    internal static async Task<IResult> RequesterCommandsAsync(Guid id, long? after, ZelvoDbContext db, IAuditLog audit, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var session = await MineOpenAsync(db, audit, user, id, time.GetUtcNow(), cancellationToken, tracked: false);
        return session is null ? NotFound() : TypedResults.Ok(await CommandsAsync(db, session, after, cancellationToken));
    }

    // ---------- shared ----------

    /// <summary>Ends sessions that waited, or were idle, too long, and deletes their batches (also run by <see cref="CobrowseJobs"/>).</summary>
    internal static async Task<int> EndExpiredAsync(ZelvoDbContext db, IAuditLog audit, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var idle = now - IdleAfter;
        var stale = await db.CobrowseSessions.Where(s => s.State != CobrowseState.Ended
            && (((s.State == CobrowseState.WaitingForAgent || s.State == CobrowseState.Requested) && s.ExpiresAt <= now) || s.LastActivityAt <= idle))
            .ToListAsync(cancellationToken);
        if (stale.Count == 0)
        {
            return 0;
        }

        foreach (var session in stale)
        {
            await EndAsync(db, audit, session, session.State == CobrowseState.Active ? CobrowseEndReason.Idle : CobrowseEndReason.Expired, now, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return stale.Count;
    }

    private static async Task EndAsync(ZelvoDbContext db, IAuditLog audit, CobrowseSession session, CobrowseEndReason reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        End(session, reason, now);
        await db.CobrowseEvents.Where(e => e.SessionId == session.Id).ExecuteDeleteAsync(cancellationToken);
        audit.Add(AuditCategory.Change, "cobrowse.ended", "cobrowse", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = reason.ToString(), ["seconds"] = Seconds(session) });
    }

    private static void End(CobrowseSession session, CobrowseEndReason reason, DateTimeOffset now)
    {
        session.State = CobrowseState.Ended;
        session.Control = CobrowseControl.None;
        session.EndReason = reason;
        session.EndedAt = now;
        session.CodeHash = null;
        session.ExpiresAt = null;
    }

    private static long? Seconds(CobrowseSession session) =>
        session.AcceptedAt is { } accepted && session.EndedAt is { } ended ? (long)(ended - accepted).TotalSeconds : null;

    private static async Task<CobrowseSession?> RunningForAgentAsync(ZelvoDbContext db, IAuditLog audit, CurrentUser user, Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await EndExpiredAsync(db, audit, now, cancellationToken);
        return await db.CobrowseSessions.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == user.Account!.Id && s.State != CobrowseState.Ended, cancellationToken);
    }

    private static async Task<CobrowseSession?> MineOpenAsync(ZelvoDbContext db, IAuditLog audit, CurrentUser user, Guid id, DateTimeOffset now, CancellationToken cancellationToken, bool tracked = true)
    {
        await EndExpiredAsync(db, audit, now, cancellationToken);
        var query = tracked ? db.CobrowseSessions : db.CobrowseSessions.AsNoTracking();
        return await query.SingleOrDefaultAsync(s => s.Id == id && s.RequesterId == user.Account!.Id && s.State != CobrowseState.Ended, cancellationToken);
    }

    private static async Task<CobrowseCommandsResponse> CommandsAsync(ZelvoDbContext db, CobrowseSession session, long? after, CancellationToken cancellationToken)
    {
        var from = after ?? 0;
        var rows = session.State == CobrowseState.Active
            ? await db.CobrowseEvents.AsNoTracking().Where(e => e.SessionId == session.Id && e.Direction == CobrowseDirection.ToRequester && e.Sequence > from)
                .OrderBy(e => e.Sequence).Take(100).Select(e => new { e.Sequence, e.Payload }).ToListAsync(cancellationToken)
            : [];
        return new CobrowseCommandsResponse(session.State, session.Control, rows.Select(r => new CobrowseBatch(r.Sequence, JsonNode.Parse(r.Payload))).ToList());
    }

    private static async Task SaveAndTellAsync(ZelvoDbContext db, ITenantContext tenant, CobrowseSession session, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        var people = new List<Guid> { session.RequesterId };
        if (session.AgentId is { } agent)
        {
            people.Add(agent);
        }

        await LiveEvent.NotifyAsync(db, people.Select(p => LiveEvent.CobrowseChanged(tenant.TenantId!.Value, p)), cancellationToken);
    }

    private static string? ReadPermission(TicketType type) => type switch
    {
        TicketType.Incident => Permissions.IncidentsRead,
        TicketType.ServiceRequest => Permissions.RequestsRead,
        TicketType.Complaint or TicketType.Inquiry or TicketType.Suggestion => Permissions.VoiceRead,
        _ => null,
    };

    internal static string CodeHash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private static async Task<CobrowseSessionResponse> ResponseAsync(ZelvoDbContext db, CobrowseSession session, CancellationToken cancellationToken) =>
        (await ResponsesAsync(db, [session], cancellationToken))[0];

    private static async Task<List<CobrowseSessionResponse>> ResponsesAsync(ZelvoDbContext db, List<CobrowseSession> sessions, CancellationToken cancellationToken)
    {
        var people = sessions.SelectMany(s => s.AgentId is { } a ? new[] { s.RequesterId, a } : [s.RequesterId]).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName, u.Email }).ToDictionaryAsync(u => u.Id, cancellationToken);
        var tickets = sessions.Where(s => s.TicketId is not null).Select(s => s.TicketId!.Value).Distinct().ToList();
        var numbers = await db.Tickets.AsNoTracking().Where(t => tickets.Contains(t.Id)).Select(t => new { t.Id, t.Number, t.Type }).ToDictionaryAsync(t => t.Id, cancellationToken);
        string Name(Guid id) => names.TryGetValue(id, out var n) ? n.DisplayName ?? n.Email ?? "" : "";
        return [.. sessions.Select(s => new CobrowseSessionResponse(
            s.Id, s.State, s.Control, s.RequesterId, Name(s.RequesterId), s.AgentId, s.AgentId is { } a ? Name(a) : null,
            s.TicketId, s.TicketId is { } t && numbers.TryGetValue(t, out var n) ? n.Number : null,
            s.TicketId is { } t2 && numbers.TryGetValue(t2, out var n2) ? n2.Type.ToString() : null,
            s.ChatSessionId, s.CreatedAt, s.AcceptedAt, s.EndedAt, s.EndReason, s.ExpiresAt, s.AgentNote))];
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static IResult NotFound() => ApiProblem.Create(StatusCodes.Status404NotFound, "not-found", "No such co-browse session of yours.");

    private static IResult NotRunning() => ApiProblem.Create(StatusCodes.Status409Conflict, "not-running", "The session is not running.");

    private static IResult Busy() => ApiProblem.Create(StatusCodes.Status409Conflict, "cobrowse-busy", "This person already has a co-browse session.");

    private static IResult Off() => ApiProblem.Create(StatusCodes.Status409Conflict, "cobrowse-off", "Co-browse is turned off for this organisation.");
}

/// <summary>Start a co-browse session: one of a ticket, a chat or the requester's code.</summary>
public sealed class StartCobrowseRequest
{
    /// <summary>A ticket of the requester that the agent may read.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>A live chat the agent handles, with a signed-in visitor.</summary>
    public Guid? ChatSessionId { get; init; }

    /// <summary>The six-digit code from the requester's "Get help".</summary>
    [StringLength(12)]
    public string? Code { get; init; }
}

/// <summary>A command from the agent to the requester's page.</summary>
public sealed class CobrowseCommand
{
    /// <summary>highlight, pointer, click, type, scroll or snapshot.</summary>
    [Required, StringLength(20)]
    public required string Kind { get; init; }

    /// <summary>The element (rrweb's node id) for highlight, click and type.</summary>
    public int? NodeId { get; init; }

    /// <summary>The pointer's or scroll's position across the page, 0 to 1.</summary>
    public double? X { get; init; }

    /// <summary>The pointer's or scroll's position down the page, 0 to 1.</summary>
    public double? Y { get; init; }

    /// <summary>The text to type.</summary>
    public string? Text { get; init; }
}

/// <summary>The agent's note.</summary>
public sealed class CobrowseNoteRequest
{
    /// <summary>Up to 2,000 characters; empty removes it.</summary>
    public string? Note { get; init; }
}

/// <summary>The requester's answer to a request for control.</summary>
public sealed class CobrowseControlRequest
{
    /// <summary>True to allow control; false to refuse or withdraw it.</summary>
    public bool Granted { get; init; }
}

/// <summary>Why the requester ends the session.</summary>
public sealed class CobrowseEndRequest
{
    /// <summary>The page left the portal.</summary>
    public bool LeftPortal { get; init; }
}

/// <summary>A batch of the requester's page.</summary>
public sealed class CobrowseBatchRequest
{
    /// <summary>rrweb events, masked in the browser.</summary>
    public List<JsonElement>? Events { get; init; }

    /// <summary>The page's path (without the query).</summary>
    public string? Path { get; init; }

    /// <summary>The page is masked as a whole (sign-in, payments, privacy and account pages): no events, only this.</summary>
    public bool Masked { get; init; }

    /// <summary>This batch starts with a full snapshot.</summary>
    public bool Snapshot { get; init; }
}

/// <summary>A co-browse session.</summary>
public sealed record CobrowseSessionResponse(
    Guid Id, CobrowseState State, CobrowseControl Control, Guid RequesterId, string RequesterName, Guid? AgentId, string? AgentName,
    Guid? TicketId, string? TicketNumber, string? TicketType, Guid? ChatSessionId, DateTimeOffset CreatedAt, DateTimeOffset? AcceptedAt,
    DateTimeOffset? EndedAt, CobrowseEndReason? EndReason, DateTimeOffset? ExpiresAt, string? AgentNote);

/// <summary>A "Get help" code, shown once.</summary>
public sealed record CobrowseCodeResponse(Guid SessionId, string Code, DateTimeOffset ExpiresAt);

/// <summary>One relayed batch.</summary>
public sealed record CobrowseBatch(long Sequence, JsonNode? Payload);

/// <summary>The requester's batches for the agent.</summary>
public sealed record CobrowseEventsResponse(CobrowseState State, CobrowseControl Control, IReadOnlyList<CobrowseBatch> Items);

/// <summary>The agent's commands for the requester.</summary>
public sealed record CobrowseCommandsResponse(CobrowseState State, CobrowseControl Control, IReadOnlyList<CobrowseBatch> Items);

/// <summary>A command accepted.</summary>
public sealed record CobrowseCommandResponse(long Sequence);
