using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Events;
using Zelvo.Data;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Workflows;
using Zelvo.Workflows.Rules;

namespace Zelvo.Api.Runbooks;

/// <summary>What a trigger looks at.</summary>
public enum RunbookTriggerKind
{
    /// <summary>A new alert group: the conditions of event rules (source, severity, class, business service, label, text, host, time of day).</summary>
    Alert,

    /// <summary>A new incident: <c>category</c> and <c>ciClass</c> (with those below) and <c>priority</c>.</summary>
    Incident,
}

/// <summary>One trigger of a runbook (task R2).</summary>
/// <param name="Kind">Alerts or incidents.</param>
/// <param name="Match">All conditions, or any.</param>
/// <param name="Conditions">At least one condition.</param>
public sealed record RunbookTriggerRule(RunbookTriggerKind Kind, ConditionMatch Match, IReadOnlyList<WorkflowCondition> Conditions);

/// <summary>
/// When a runbook may start without a person asking, and within which limits (task R2, decisions 11
/// to 13 of the Phase 4 plan). Part of the version: it is dry run and approved with the steps.
/// </summary>
public sealed record RunbookAutomatic
{
    /// <summary>Most triggers.</summary>
    public const int MaxTriggers = 10;

    /// <summary>What new alerts and incidents must look like.</summary>
    public IReadOnlyList<RunbookTriggerRule> Triggers { get; init; } = [];

    /// <summary>A matching trigger starts it (medium and high risk after approval); otherwise it is only offered to agents and the AI.</summary>
    public bool StartItself { get; init; }

    /// <summary>It may also start on items in a maintenance window.</summary>
    public bool InMaintenance { get; init; }

    /// <summary>Most automatic runs on one item in an hour.</summary>
    public int PerItemPerHour { get; init; } = 3;

    /// <summary>Most runs going on at the same time.</summary>
    public int AtATime { get; init; } = 2;

    /// <summary>Failed automatic runs in a row that pause its automatic runs.</summary>
    public int PauseAfterFailures { get; init; } = 3;

    /// <summary>How long a finished run waits for its alerts to clear before it counts as failed; 0: not at all.</summary>
    public int VerifyMinutes { get; init; } = 10;

    /// <summary>What applies when a rule names a runbook whose version says nothing.</summary>
    public static RunbookAutomatic Default { get; } = new();

    /// <summary>What is wrong with it.</summary>
    public IEnumerable<RunbookProblem> Problems()
    {
        if (PerItemPerHour is < 1 or > 60 || AtATime is < 1 or > 20 || PauseAfterFailures is < 1 or > 20 || VerifyMinutes is < 0 or > 240)
        {
            yield return new(null, "limits-invalid");
        }

        if (Triggers.Count > MaxTriggers)
        {
            yield return new(null, "too-many-triggers");
        }

        if (StartItself && Triggers.Count == 0)
        {
            yield return new(null, "trigger-required");
        }

        for (var i = 0; i < Triggers.Count; i++)
        {
            var trigger = Triggers[i];
            var conditions = trigger.Conditions ?? [];
            // A trigger without conditions would match everything.
            if (!Enum.IsDefined(trigger.Kind) || !Enum.IsDefined(trigger.Match) || conditions.Count == 0 || conditions.Any(c => c is null)
                || (trigger.Kind == RunbookTriggerKind.Alert ? EventConditions.Problems(conditions).Any() : !conditions.All(IncidentConditions.IsValid)))
            {
                yield return new(null, "trigger-invalid", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>The first trigger that names something that no longer exists.</summary>
    public async Task<RunbookProblem?> UnknownAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        for (var i = 0; i < Triggers.Count; i++)
        {
            foreach (var condition in Triggers[i].Conditions)
            {
                var ids = EventConditions.Ids(condition).Distinct().ToList();
                var found = condition.Field switch
                {
                    EventConditions.Source => await db.MonitoringSources.CountAsync(x => ids.Contains(x.Id), cancellationToken),
                    EventConditions.CiClass => await db.CiClasses.CountAsync(x => ids.Contains(x.Id), cancellationToken),
                    EventConditions.BusinessService => await db.ConfigurationItems.CountAsync(x => ids.Contains(x.Id), cancellationToken),
                    RuleFields.Category => await db.Categories.CountAsync(x => ids.Contains(x.Id), cancellationToken),
                    _ => ids.Count,
                };
                if (found != ids.Count)
                {
                    return new(null, "trigger-invalid", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        return null;
    }
}

/// <summary>What triggers on incidents look at.</summary>
internal sealed record IncidentFacts(IReadOnlySet<Guid> Categories, IReadOnlySet<Guid> Classes, int Priority);

/// <summary>Conditions of triggers on incidents: <c>category</c> and <c>ciClass</c> with <c>in</c> / <c>notIn</c>; <c>priority</c> with <c>eq</c>, <c>lte</c> (at least as urgent) or <c>gte</c>, 1 to 5.</summary>
internal static class IncidentConditions
{
    public static bool IsValid(WorkflowCondition condition) => condition.Field switch
    {
        RuleFields.Category or EventConditions.CiClass => condition.Op is RuleOperators.In or RuleOperators.NotIn && EventConditions.Ids(condition).Any()
            && EventConditions.Ids(condition).Count() == RuleDocuments.Values(condition.Value)?.Count,
        RuleFields.Priority => condition.Op is RuleOperators.Eq or RuleOperators.Lte or RuleOperators.Gte && Level(condition) is >= 1 and <= 5,
        _ => false,
    };

    public static bool Matches(RunbookTriggerRule trigger, IncidentFacts facts) =>
        trigger.Match == ConditionMatch.Any ? trigger.Conditions.Any(c => Holds(c, facts)) : trigger.Conditions.All(c => Holds(c, facts));

    private static bool Holds(WorkflowCondition condition, IncidentFacts facts) => condition.Field switch
    {
        RuleFields.Category => EventConditions.Ids(condition).Any(facts.Categories.Contains) != (condition.Op == RuleOperators.NotIn),
        EventConditions.CiClass => EventConditions.Ids(condition).Any(facts.Classes.Contains) != (condition.Op == RuleOperators.NotIn),
        RuleFields.Priority => condition.Op switch
        {
            RuleOperators.Eq => facts.Priority == Level(condition),
            RuleOperators.Lte => facts.Priority <= Level(condition),
            RuleOperators.Gte => facts.Priority >= Level(condition),
            _ => false,
        },
        _ => false,
    };

    private static int? Level(WorkflowCondition condition) => condition.Value is JsonValue v && v.TryGetValue<int>(out var level) ? level : null;

    /// <summary>The facts of an incident.</summary>
    public static async Task<IncidentFacts> LoadAsync(ZelvoDbContext db, Data.Tickets.Ticket ticket, CancellationToken cancellationToken)
    {
        var classIds = await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == ticket.Id)
            .Join(db.ConfigurationItems.AsNoTracking(), l => l.ConfigurationItemId, i => i.Id, (_, i) => i.ClassId).Distinct().ToListAsync(cancellationToken);
        var classes = new HashSet<Guid>();
        if (classIds.Count > 0)
        {
            var index = await CiClassIndex.LoadAsync(db, cancellationToken);
            classes.UnionWith(classIds.SelectMany(index.Lineage).Select(c => c.Id));
        }

        return new IncidentFacts((await Zelvo.Tickets.TicketRouter.AncestryAsync(db.Categories, ticket.CategoryId, cancellationToken)).ToHashSet(), classes, ticket.Incident?.Priority ?? 5);
    }
}
