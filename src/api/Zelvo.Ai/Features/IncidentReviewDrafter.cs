using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Zelvo.Ai.Features;

/// <summary>One entry of the review's timeline as the AI sees it: its reference (<c>e1</c>, …), time, kind and text.</summary>
public sealed record ReviewTimelineInput(string Ref, DateTimeOffset At, string Kind, string Text);

/// <summary>A drafted section: its text in the requested language and the timeline entries it rests on.</summary>
public sealed record DraftedSection(string? Text, IReadOnlyList<string> Sources);

/// <summary>A drafted action item.</summary>
/// <param name="Title">What to do.</param>
/// <param name="Description">More detail.</param>
/// <param name="Kind"><c>Task</c>, <c>Problem</c>, <c>Change</c> or <c>Improvement</c>.</param>
/// <param name="Sources">The timeline entries it rests on.</param>
public sealed record DraftedAction(string Title, string? Description, string Kind, IReadOnlyList<string> Sources);

/// <summary>What the AI drafted for a review in one language.</summary>
public sealed record ReviewDraft(
    bool Succeeded, string? Title, DraftedSection Summary, DraftedSection Impact, DraftedSection RootCause, DraftedSection Lessons,
    IReadOnlyList<DraftedAction> Actions, AiResult Call);

/// <summary>
/// Drafts a post-incident review (module 24, task P1; feature <see cref="AiFeatures.IncidentReview"/>;
/// product owner decision 16) through the gateway (masked, guarded, AI log and audit). Zelvo built
/// the timeline and the impact figures from the incident's own records; the AI writes the summary,
/// the impact, the root cause, the lessons and action items in one language, and every statement
/// names the timeline entries it rests on. References the AI makes up are dropped, so each
/// statement points only to real source events.
/// </summary>
public sealed class IncidentReviewDrafter(IAiGateway gateway)
{
    /// <summary>Most timeline entries sent.</summary>
    public const int MaxEntries = 200;

    /// <summary>Most action items kept.</summary>
    public const int MaxActions = 10;

    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal) { "Task", "Problem", "Change", "Improvement" };

    /// <summary>Drafts the review in <paramref name="language"/> (<c>en</c> or <c>ar</c>); <paramref name="personalValues"/> are masked.</summary>
    public async Task<ReviewDraft> DraftAsync(
        string reviewId, string language, string incident, IReadOnlyList<ReviewTimelineInput> timeline, string impactFacts, string? analysis,
        IReadOnlyCollection<string> personalValues, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var entries = timeline.Take(MaxEntries).ToList();
        var known = entries.Select(e => e.Ref).ToHashSet(StringComparer.Ordinal);
        var listing = new StringBuilder();
        foreach (var entry in entries)
        {
            listing.Append(CultureInfo.InvariantCulture, $"{entry.Ref} {entry.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC [{entry.Kind}] {AiText.Cut(entry.Text, 300)}\n");
        }

        var inputs = new List<AiInput> { new("incident", AiText.Cut(incident, 2000)), new("timeline", listing.ToString()), new("impact", impactFacts) };
        if (!string.IsNullOrWhiteSpace(analysis))
        {
            inputs.Add(new AiInput("problem-analysis", AiText.Cut(analysis, 4000)));
        }

        var result = await gateway.CompleteAsync(new AiRequest
        {
            Feature = AiFeatures.IncidentReview,
            Instructions = Instructions(language),
            Inputs = inputs,
            PersonalValues = personalValues,
            Json = true,
            MaxOutputTokens = 2500,
            EntityType = "incident_review",
            EntityId = reviewId,
        }, cancellationToken).ConfigureAwait(false);
        var none = new DraftedSection(null, []);
        if (!result.Succeeded)
        {
            return new ReviewDraft(false, null, none, none, none, none, [], result);
        }

        using var json = JsonDocument.Parse(result.Text!);
        var root = json.RootElement;
        DraftedSection Section(string name, int max)
        {
            if (!root.TryGetProperty(name, out var value))
            {
                return none;
            }

            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : AiText.Text(value, "text");
            text = string.IsNullOrWhiteSpace(text) ? null : AiText.Cut(text.Trim(), max);
            return new DraftedSection(text, Refs(value));
        }

        IReadOnlyList<string> Refs(JsonElement value) =>
            value.ValueKind == JsonValueKind.Object ? [.. AiText.Strings(value, "sources").Where(known.Contains).Distinct(StringComparer.Ordinal).Take(20)] : [];

        var actions = new List<DraftedAction>();
        if (root.TryGetProperty("actions", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray().Take(MaxActions))
            {
                if (AiText.Text(item, "title") is not { } title)
                {
                    continue;
                }

                var kind = AiText.Text(item, "kind") is { } k && Kinds.Contains(k) ? k : "Task";
                actions.Add(new DraftedAction(AiText.Cut(title, 300), AiText.Text(item, "description") is { } d ? AiText.Cut(d, 4000) : null, kind, Refs(item)));
            }
        }

        var heading = AiText.Text(root, "title") is { } t ? AiText.Cut(t, 300) : null;
        var summary = Section("summary", 10_000);
        return new ReviewDraft(summary.Text is not null, heading, summary, Section("impact", 10_000), Section("rootCause", 10_000), Section("lessons", 10_000), actions, result);
    }

    private static string Instructions(string language) => $$"""
        Task: incidentReview.
        You draft a blameless post-incident review of a major incident for the organisation's incident manager, who will check and edit it.
        The data blocks give the incident, its timeline (each entry has a reference such as e3, a time, a kind and what happened), the impact figures Zelvo worked out and, when a problem is linked, its root-cause analysis (5 Whys and fishbone).
        Use only what the data says. Do not guess figures or causes the data does not support; say what is still unknown. Never name or blame people; speak of teams and systems.
        Every section and action item must list in "sources" the references of the timeline entries it rests on (only references from the timeline).
        Write in {{AiText.LanguageName(language)}}.
        Action items prevent a repeat or improve the response; "kind" is Task (a piece of work for a team), Problem (find an unknown underlying cause), Change (a planned change to a system) or Improvement (a process improvement for the improvement register). At most {{MaxActions}}.
        Answer as JSON: {"title": "a short title", "summary": {"text": "what happened, in a few sentences", "sources": ["e1"]}, "impact": {"text": "who and what was affected and for how long", "sources": []}, "rootCause": {"text": "the cause as far as the data shows", "sources": []}, "lessons": {"text": "what went well and what to do better", "sources": []}, "actions": [{"title": "", "description": "", "kind": "Task", "sources": []}]}.
        """;
}
