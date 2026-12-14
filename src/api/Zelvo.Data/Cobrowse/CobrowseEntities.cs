using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Cobrowse;

/// <summary>Where a co-browse session is (module 31, task S2).</summary>
public enum CobrowseState
{
    /// <summary>The requester started "Get help" and waits for an agent to enter their code.</summary>
    WaitingForAgent,

    /// <summary>An agent asked; the requester has not answered yet.</summary>
    Requested,

    /// <summary>The requester accepted: their portal tab is mirrored to the agent.</summary>
    Active,

    /// <summary>Over: ended by either side, declined, expired, idle or the page left the portal.</summary>
    Ended,
}

/// <summary>Whether the agent may click and type on the requester's page (decision 18: a second, separate consent).</summary>
public enum CobrowseControl
{
    /// <summary>View and highlight only.</summary>
    None,

    /// <summary>The agent asked for control; the requester has not answered.</summary>
    Requested,

    /// <summary>The requester allowed control; they can withdraw it at any time.</summary>
    Granted,
}

/// <summary>Why a session ended.</summary>
public enum CobrowseEndReason
{
    /// <summary>The requester stopped it.</summary>
    Requester,

    /// <summary>The agent ended it.</summary>
    Agent,

    /// <summary>The requester declined the request.</summary>
    Declined,

    /// <summary>Nobody answered in time (the code or the request expired).</summary>
    Expired,

    /// <summary>No activity for the idle period (30 minutes).</summary>
    Idle,

    /// <summary>The requester's page left the portal.</summary>
    LeftPortal,
}

/// <summary>
/// A co-browse session (module 31, task S2; decisions 16–18 of the Phase 4 plan): an agent sees the
/// requester's Zelvo portal tab as a mirrored document (rrweb), masked in the requester's browser,
/// with their consent; control is a second consent. Sessions are not recorded: the mirrored events
/// (<see cref="CobrowseEvent"/>) are deleted when the session ends, and only the audit log (request,
/// consent, control, end) and the agent's note stay. Changes are audited explicitly by the endpoints,
/// not by change capture, because activity times change with every batch.
/// </summary>
public sealed class CobrowseSession : ITenantOwned
{
    /// <summary>Maximum length of <see cref="AgentNote"/>.</summary>
    public const int NoteMaxLength = 2000;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The requester whose portal tab is shared.</summary>
    public Guid RequesterId { get; init; }

    /// <summary>The agent who sees it; null while a "Get help" code waits for an agent.</summary>
    public Guid? AgentId { get; set; }

    /// <summary>The ticket the agent asked from (the requester's own), if any.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>The live chat the agent asked from, if any.</summary>
    public Guid? ChatSessionId { get; set; }

    /// <summary>SHA-256 of the six-digit "Get help" code while it waits for an agent.</summary>
    public string? CodeHash { get; set; }

    /// <summary>When the code or the request stops waiting.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Where the session is.</summary>
    public CobrowseState State { get; set; }

    /// <summary>Whether the agent may click and type.</summary>
    public CobrowseControl Control { get; set; } = CobrowseControl.None;

    /// <summary>Started (asked or code made).</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When the requester accepted.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>When it ended.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Why it ended.</summary>
    public CobrowseEndReason? EndReason { get; set; }

    /// <summary>Last batch, command or answer of either side (idle after 30 minutes).</summary>
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Highest event sequence used so far (events and commands share it).</summary>
    public long LastSequence { get; set; }

    /// <summary>The agent's note about the session (the only content kept, decision 18).</summary>
    public string? AgentNote { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>Which way an event goes.</summary>
public enum CobrowseDirection
{
    /// <summary>From the requester's page: rrweb events, the page's address and whether it is masked.</summary>
    ToAgent,

    /// <summary>From the agent: a highlight, a pointer, a click or typing request, a request for a new snapshot.</summary>
    ToRequester,
}

/// <summary>
/// One relayed batch of a co-browse session (task S2), kept only while the session runs and deleted
/// when it ends; a new full snapshot of the page deletes the requester's earlier batches.
/// </summary>
public sealed class CobrowseEvent : ITenantOwned
{
    /// <summary>Largest payload of one batch (JSON).</summary>
    public const int PayloadMaxLength = 2 * 1024 * 1024;

    /// <summary>Unique id.</summary>
    public long Id { get; init; }

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The session.</summary>
    public Guid SessionId { get; init; }

    /// <summary>Order within the session.</summary>
    public long Sequence { get; init; }

    /// <summary>Which way it goes.</summary>
    public CobrowseDirection Direction { get; init; }

    /// <summary>The batch as JSON.</summary>
    public required string Payload { get; init; }

    /// <summary>When it came.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
