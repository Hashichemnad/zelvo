using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zelvo.Data.Events;
using Zelvo.Workflows.Rules;

namespace Zelvo.Api.Events;

/// <summary>What an event rule's conditions look at: the first alert of a new group (task N1).</summary>
/// <param name="SourceId">The monitoring source.</param>
/// <param name="Severity">The alert's severity.</param>
/// <param name="Labels">Its labels.</param>
/// <param name="ClassAncestry">Its item's class and the classes above it.</param>
/// <param name="Reached">Its item and every item its fault reaches (business services among them).</param>
/// <param name="LocalTime">When it came, in the tenant's time zone.</param>
/// <param name="Title">Its summary.</param>
/// <param name="Host">Its host name.</param>
internal sealed record AlertFacts(
    Guid SourceId, AlertSeverity Severity, IReadOnlyDictionary<string, string> Labels, IReadOnlySet<Guid> ClassAncestry, IReadOnlySet<Guid> Reached,
    DateTime LocalTime, string Title, string? Host);

/// <summary>
/// The conditions of event rules (task N1), in C3's style: a field, an operator and a value.
/// Fields: <c>source</c>, <c>ciClass</c> (the class or below), <c>businessService</c> (reached by
/// the item's impact) with <c>in</c> / <c>notIn</c> and lists of ids; <c>severity</c> with
/// <c>in</c> / <c>notIn</c> (names) or <c>gte</c> / <c>lte</c> (at least / at most as serious as a
/// name); <c>label.&lt;name&gt;</c>, <c>title</c> and <c>host</c> with <c>eq</c>, <c>neq</c>,
/// <c>contains</c>, <c>in</c>, <c>empty</c>, <c>notEmpty</c>; and <c>timeOfDay</c> with
/// <c>between</c> and <c>{ "from": "08:00", "to": "17:00", "days": [1, 2, 3, 4, 5] }</c> in the
/// tenant's time zone (days 1 = Monday to 7 = Sunday; past midnight when to is before from).
/// </summary>
internal static class EventConditions
{
    public const string Source = "source";
    public const string Severity = "severity";
    public const string CiClass = "ciClass";
    public const string BusinessService = "businessService";
    public const string TimeOfDay = "timeOfDay";
    public const string Title = "title";
    public const string Host = "host";
    public const string LabelPrefix = "label.";
    public const string Between = "between";

    /// <summary>Most conditions per rule.</summary>
    public const int MaxConditions = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Stored conditions (none when unreadable).</summary>
    public static List<WorkflowCondition> Read(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<WorkflowCondition>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>As stored.</summary>
    public static string Write(IReadOnlyList<WorkflowCondition> conditions) => JsonSerializer.Serialize(conditions, Json);

    /// <summary>The ids a condition on <c>source</c>, <c>ciClass</c> or <c>businessService</c> names.</summary>
    public static IEnumerable<Guid> Ids(WorkflowCondition condition) =>
        (RuleDocuments.Values(condition.Value) ?? []).Select(v => Guid.TryParse(v, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty);

    /// <summary>What is wrong with <paramref name="conditions"/>: (path, message).</summary>
    public static IEnumerable<(string Field, string Message)> Problems(IReadOnlyList<WorkflowCondition> conditions)
    {
        if (conditions.Count > MaxConditions)
        {
            yield return ("conditions", $"Give at most {MaxConditions} conditions.");
        }

        for (var i = 0; i < conditions.Count; i++)
        {
            var c = conditions[i];
            var at = $"conditions[{i}]";
            var problem = c.Field switch
            {
                Source or CiClass or BusinessService => c.Op is RuleOperators.In or RuleOperators.NotIn && Ids(c).Any() && Ids(c).Count() == (RuleDocuments.Values(c.Value)?.Count ?? -1)
                    ? null : "Choose one or more, with is one of or is none of.",
                Severity => c.Op switch
                {
                    RuleOperators.In or RuleOperators.NotIn => RuleDocuments.Values(c.Value) is { Count: > 0 } names && names.All(n => Enum.TryParse<AlertSeverity>(n, false, out _))
                        ? null : "Choose one or more severities.",
                    RuleOperators.Gte or RuleOperators.Lte => c.Value is JsonValue v && v.TryGetValue<string>(out var name) && Enum.TryParse<AlertSeverity>(name, false, out _)
                        ? null : "Choose a severity.",
                    _ => "Use is one of, is none of, at least or at most.",
                },
                TimeOfDay => c.Op == Between && Window(c.Value) is not null ? null : "Give the times as HH:mm and the days as 1 (Monday) to 7 (Sunday).",
                Title or Host => TextProblem(c),
                _ when LabelOf(c.Field) is { } label => label.Length <= 100 ? TextProblem(c) : "Name the label in up to 100 characters.",
                _ => "This field cannot be used in event rules.",
            };
            if (problem is not null)
            {
                yield return (at, problem);
            }
        }
    }

    /// <summary>Whether <paramref name="conditions"/> hold for <paramref name="facts"/>.</summary>
    public static bool Matches(IReadOnlyList<WorkflowCondition> conditions, Data.Workflows.ConditionMatch match, AlertFacts facts) =>
        conditions.Count == 0 || (match == Data.Workflows.ConditionMatch.Any ? conditions.Any(c => Holds(c, facts)) : conditions.All(c => Holds(c, facts)));

    /// <summary>The label a <c>label.&lt;name&gt;</c> field names.</summary>
    public static string? LabelOf(string field) =>
        field.StartsWith(LabelPrefix, StringComparison.Ordinal) && field.Length > LabelPrefix.Length ? field[LabelPrefix.Length..] : null;

    private static bool Holds(WorkflowCondition c, AlertFacts facts) => c.Field switch
    {
        Source => In(c, Ids(c).Contains(facts.SourceId)),
        CiClass => In(c, Ids(c).Any(facts.ClassAncestry.Contains)),
        BusinessService => In(c, Ids(c).Any(facts.Reached.Contains)),
        Severity => c.Op switch
        {
            RuleOperators.In => (RuleDocuments.Values(c.Value) ?? []).Contains(facts.Severity.ToString(), StringComparer.Ordinal),
            RuleOperators.NotIn => !(RuleDocuments.Values(c.Value) ?? []).Contains(facts.Severity.ToString(), StringComparer.Ordinal),
            // Critical is the first: "at least High" holds for Critical and High.
            RuleOperators.Gte => Named(c) is { } at && facts.Severity <= at,
            RuleOperators.Lte => Named(c) is { } most && facts.Severity >= most,
            _ => false,
        },
        TimeOfDay => Window(c.Value) is { } window && window.Holds(facts.LocalTime),
        Title => Text(c, facts.Title),
        Host => Text(c, facts.Host),
        _ when LabelOf(c.Field) is { } label => Text(c, facts.Labels.GetValueOrDefault(label)),
        _ => false,
    };

    private static bool In(WorkflowCondition c, bool contained) => c.Op == RuleOperators.NotIn ? !contained : contained;

    private static AlertSeverity? Named(WorkflowCondition c) =>
        c.Value is JsonValue v && v.TryGetValue<string>(out var name) && Enum.TryParse<AlertSeverity>(name, false, out var severity) ? severity : null;

    private static string? TextProblem(WorkflowCondition c) => c.Op switch
    {
        RuleOperators.Empty or RuleOperators.NotEmpty => null,
        RuleOperators.In or RuleOperators.NotIn => RuleDocuments.Values(c.Value) is { Count: > 0 } ? null : "Give one or more values.",
        RuleOperators.Eq or RuleOperators.Neq or RuleOperators.Contains => c.Value is JsonValue v && v.TryGetValue<string>(out var s) && s.Length is > 0 and <= 300
            ? null : "Give a value of up to 300 characters.",
        _ => "Use equals, is not, contains, is one of, is empty or is not empty.",
    };

    private static bool Text(WorkflowCondition c, string? value)
    {
        var given = c.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return c.Op switch
        {
            RuleOperators.Empty => string.IsNullOrEmpty(value),
            RuleOperators.NotEmpty => !string.IsNullOrEmpty(value),
            RuleOperators.Eq => value is not null && string.Equals(value, given, StringComparison.OrdinalIgnoreCase),
            RuleOperators.Neq => !string.Equals(value, given, StringComparison.OrdinalIgnoreCase),
            RuleOperators.Contains => value is not null && given is not null && value.Contains(given, StringComparison.OrdinalIgnoreCase),
            RuleOperators.In => value is not null && (RuleDocuments.Values(c.Value) ?? []).Contains(value, StringComparer.OrdinalIgnoreCase),
            RuleOperators.NotIn => value is null || !(RuleDocuments.Values(c.Value) ?? []).Contains(value, StringComparer.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>A daily time window.</summary>
    internal sealed record DailyWindow(TimeOnly From, TimeOnly To, IReadOnlySet<int> Days)
    {
        public bool Holds(DateTime local)
        {
            var time = TimeOnly.FromDateTime(local);
            var day = local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;
            if (From <= To)
            {
                return (Days.Count == 0 || Days.Contains(day)) && time >= From && time < To;
            }

            // Past midnight: the part after midnight belongs to the day before.
            var previous = day == 1 ? 7 : day - 1;
            return (time >= From && (Days.Count == 0 || Days.Contains(day))) || (time < To && (Days.Count == 0 || Days.Contains(previous)));
        }
    }

    /// <summary>The window of a <c>timeOfDay</c> value.</summary>
    public static DailyWindow? Window(JsonNode? value)
    {
        if (value is not JsonObject o
            || !TimeOnly.TryParseExact(o["from"]?.GetValue<string>() ?? string.Empty, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !TimeOnly.TryParseExact(o["to"]?.GetValue<string>() ?? string.Empty, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || from == to)
        {
            return null;
        }

        var days = new HashSet<int>();
        if (o["days"] is JsonArray list)
        {
            foreach (var d in list)
            {
                if (d is not JsonValue v || !v.TryGetValue<int>(out var day) || day is < 1 or > 7)
                {
                    return null;
                }

                days.Add(day);
            }
        }

        return new DailyWindow(from, to, days);
    }
}
