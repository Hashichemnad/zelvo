namespace Zelvo.Tickets.Reports;

/// <summary>What an evidence figure counts.</summary>
public enum EvidenceUnit
{
    /// <summary>A number of records.</summary>
    Count,

    /// <summary>A share in percent.</summary>
    Percent,

    /// <summary>Minutes.</summary>
    Minutes,

    /// <summary>Hours.</summary>
    Hours,
}

/// <summary>One figure of a section; the key names it in the report texts.</summary>
/// <param name="Key">Which figure.</param>
/// <param name="Value">Its value; null without data.</param>
/// <param name="Unit">What it counts.</param>
public sealed record EvidenceFigure(string Key, double? Value, EvidenceUnit Unit);

/// <summary>A review, approval or decision behind a record: who and when.</summary>
/// <param name="Action">What was done (Approved, Reviewed, BoardApproved and so on).</param>
/// <param name="By">Who; null for the customer, and for people whose data was erased.</param>
/// <param name="At">When.</param>
/// <param name="Note">What they wrote.</param>
public sealed record EvidenceApproval(string Action, string? By, DateTimeOffset? At, string? Note);

/// <summary>A record that shows the process at work.</summary>
/// <param name="Kind">The kind of record (incident, change, contract and so on).</param>
/// <param name="Number">Its number, code or tag.</param>
/// <param name="Title">Its title.</param>
/// <param name="State">Its state or outcome.</param>
/// <param name="At">When it was decided, resolved or last changed.</param>
/// <param name="Path">Its page in Zelvo, after the language; null for records without a page.</param>
/// <param name="Approvals">Who reviewed or approved it, and when.</param>
/// <param name="People">How many people hold a role; null for other records.</param>
public sealed record EvidenceSample(
    string Kind, string? Number, ReportName Title, string? State, DateTimeOffset? At, string? Path, IReadOnlyList<EvidenceApproval> Approvals, int? People = null);

/// <summary>One part of ISO/IEC 20000-1: figures of the period and sample records.</summary>
/// <param name="Key">Which section.</param>
/// <param name="Clauses">The clauses of ISO/IEC 20000-1:2018 it supports (<c>docs/certification/iso20000-1.md</c>).</param>
/// <param name="Figures">Figures of the period.</param>
/// <param name="Samples">The latest records; null when the reader may not read this kind of record.</param>
public sealed record EvidenceSection(string Key, IReadOnlyList<string> Clauses, IReadOnlyList<EvidenceFigure> Figures, IReadOnlyList<EvidenceSample>? Samples);

/// <summary>A verification of the audit log's hash chain.</summary>
/// <param name="Valid">No entry was changed, removed or reordered.</param>
/// <param name="EventsChecked">Entries found intact.</param>
/// <param name="FirstInvalidSequence">The first entry that is not; null when the chain is intact.</param>
/// <param name="HeadHash">Hash of the newest entry, when this report verified the chain itself. Keep it to detect entries removed later.</param>
/// <param name="VerifiedAt">When.</param>
/// <param name="VerifiedBy">Who pressed the button; null when this report verified the chain itself.</param>
public sealed record EvidenceAudit(bool Valid, long EventsChecked, long? FirstInvalidSequence, string? HeadHash, DateTimeOffset VerifiedAt, string? VerifiedBy);

/// <summary>
/// Evidence for an ISO/IEC 20000-1 audit (module 32, task Q2): a section per group of clauses with
/// the period's figures, sample records with links, and the reviews and approvals behind them, and
/// the verification of the audit log.
/// </summary>
/// <param name="From">First day.</param>
/// <param name="To">Last day.</param>
/// <param name="Sections">The sections.</param>
/// <param name="Audit">The verification; null when nobody has verified the log yet (the page only).</param>
public sealed record EvidenceReport(DateOnly From, DateOnly To, IReadOnlyList<EvidenceSection> Sections, EvidenceAudit? Audit);
