using System.Text.RegularExpressions;

namespace Zelvo.Tickets.Reports;

/// <summary>A kind of work time is logged for (task T3). Inactive ones stay on old entries but cannot be chosen.</summary>
/// <param name="Key">Lower-case letters, digits and hyphens.</param>
/// <param name="Name">Name in English and Arabic.</param>
/// <param name="Billable">Whether new entries of this kind start as billable.</param>
/// <param name="Active">Whether it can be chosen.</param>
public sealed partial record WorkType(string Key, SettingText Name, bool Billable, bool Active)
{
    /// <summary>Whether <paramref name="key"/> is a valid key.</summary>
    public static bool IsKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,48}[a-z0-9])?$")]
    private static partial Regex KeyPattern();
}

/// <summary>Settings → Time tracking (module 30, task T3; decision 8 of the Phase 4 plan).</summary>
/// <param name="EditDays">For how many days back people add and change their own time; team leads any day.</param>
/// <param name="WorkTypes">The kinds of work, in order.</param>
public sealed record TimeSettingsValue(int EditDays, IReadOnlyList<WorkType> WorkTypes)
{
    /// <summary>Setting key.</summary>
    public const string Key = "time.settings";

    /// <summary>Most kinds of work.</summary>
    public const int MaxWorkTypes = 30;

    /// <summary>Longest time to edit.</summary>
    public const int MaxEditDays = 90;

    /// <summary>The defaults: a week, and the usual kinds of service work.</summary>
    public static TimeSettingsValue Default { get; } = new(7,
    [
        new("remote-support", new("Remote support", "دعم عن بُعد"), true, true),
        new("on-site", new("On-site visit", "زيارة ميدانية"), true, true),
        new("installation", new("Installation and set-up", "تركيب وإعداد"), true, true),
        new("consulting", new("Advice and meetings", "استشارات واجتماعات"), true, true),
        new("travel", new("Travel", "تنقل"), false, true),
        new("internal", new("Internal work", "عمل داخلي"), false, true),
    ]);

    /// <summary>0–90 days; 1–30 kinds with unique keys and names, at least one active.</summary>
    public bool IsValid() =>
        EditDays is >= 0 and <= MaxEditDays
        && WorkTypes is { Count: > 0 and <= MaxWorkTypes }
        && WorkTypes.All(t => t is not null && WorkType.IsKey(t.Key) && t.Name is { IsValid: true })
        && WorkTypes.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count() == WorkTypes.Count
        && WorkTypes.Any(t => t.Active);
}
