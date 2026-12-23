using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Clients;

/// <summary>
/// Working time on a ticket, or on one of its tasks (module 30, task T3; decision 8 of the Phase 4
/// plan). It belongs to the ticket's client. Time only, never a price: the organisation's own
/// billing system takes the report.
/// </summary>
public sealed class TimeEntry : ITenantOwned, IAuditedEntity
{
    /// <summary>Most minutes of one entry: a day.</summary>
    public const int MaxMinutes = 1440;

    /// <summary>Maximum length of <see cref="WorkType"/>.</summary>
    public const int WorkTypeMaxLength = 50;

    /// <summary>Maximum length of <see cref="Note"/>.</summary>
    public const int NoteMaxLength = 1000;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The ticket worked on, of any record type.</summary>
    public required Guid TicketId { get; init; }

    /// <summary>The ticket's task, when the time was for one.</summary>
    public Guid? TaskId { get; set; }

    /// <summary>Who worked.</summary>
    public required Guid PersonId { get; init; }

    /// <summary>The day, in the organisation's time zone.</summary>
    public required DateOnly Date { get; set; }

    /// <summary>How long, in minutes.</summary>
    public required int Minutes { get; set; }

    /// <summary>Whether it counts as billable time.</summary>
    public bool Billable { get; set; }

    /// <summary>Key of the kind of work (Settings → Time tracking).</summary>
    public required string WorkType { get; set; }

    /// <summary>What was done, for staff; never shown to the client.</summary>
    public string? Note { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>A person's running timer, kept on the server so it survives closing the page (task T3): one per person.</summary>
public sealed class TimeTimer : ITenantOwned
{
    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Whose timer.</summary>
    public required Guid PersonId { get; init; }

    /// <summary>The ticket worked on.</summary>
    public required Guid TicketId { get; init; }

    /// <summary>The ticket's task, when the time is for one.</summary>
    public Guid? TaskId { get; init; }

    /// <summary>When it was started.</summary>
    public required DateTimeOffset StartedAt { get; init; }
}

/// <summary>
/// The hours a client's contract covers per month, from a month on (task T3; optional, decision 8).
/// A change is a new row for its month, so the reports of earlier months stay as they were.
/// </summary>
public sealed class ClientContract : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Most hours a month.</summary>
    public const int MaxHours = 100_000;

    /// <summary>Maximum length of each language of <see cref="OverageNote"/>.</summary>
    public const int NoteMaxLength = 500;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The client.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>First day of the month it applies from.</summary>
    public required DateOnly FromMonth { get; init; }

    /// <summary>Billable hours a month it covers; null when the contract ends with this month.</summary>
    public decimal? HoursPerMonth { get; set; }

    /// <summary>What applies beyond those hours, shown on the report.</summary>
    public LocalizedText OverageNote { get; set; } = new(null, null);

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
