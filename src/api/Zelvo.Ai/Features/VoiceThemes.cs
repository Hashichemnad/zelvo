using System.Globalization;
using System.Text.Json;
using Zelvo.Data.Localization;

namespace Zelvo.Ai.Features;

/// <summary>What the AI made of a group of complaints and suggestions.</summary>
/// <param name="Shared">They share one subject, with at least <see cref="VoiceThemeNamer.MinimumConfidence"/> confidence.</param>
/// <param name="Confidence">How sure, 0–100.</param>
/// <param name="Title">A short title in English and Arabic.</param>
/// <param name="Description">What the records share, in English and Arabic.</param>
/// <param name="Members">The records that belong (those the AI left out are dropped).</param>
/// <param name="Call">The AI call.</param>
public sealed record VoiceThemeNaming(bool Shared, int Confidence, LocalizedText Title, LocalizedText Description, IReadOnlyList<GroupedIncident> Members, AiResult Call);

/// <summary>
/// Names and describes a theme of complaints and suggestions (module 25, task P2; feature
/// <see cref="AiFeatures.VoiceThemes"/>; product owner decision 17) through the gateway (masked,
/// guarded, AI log and audit). Zelvo grouped the records by their words
/// (<see cref="SimilarIncidentGroups"/>); the AI only names the theme and leaves out records that do
/// not fit. Records are sent by reference, never with the requester.
/// </summary>
public sealed class VoiceThemeNamer(IAiGateway gateway)
{
    /// <summary>Most records of a group the AI sees.</summary>
    public const int MaxShown = 40;

    /// <summary>Lowest confidence kept.</summary>
    public const int MinimumConfidence = 60;

    private const string Instructions = """
        Task: voiceThemes.
        The data block lists complaints and suggestions customers sent over the last months, each with a reference such as r1 and its type. Texts may be in English or Arabic, Modern Standard or Gulf dialect.
        Zelvo grouped them because their words are similar. Do they share one subject that the organisation could improve (the same service, process, place or experience)?
        Leave out records that do not fit the shared subject. Never name people. Write the Arabic in formal Modern Standard Arabic.
        Answer as JSON: {"shared": true or false, "confidence": 0 to 100, "title": {"en": "a short theme title, at most 10 words", "ar": "the same title in Arabic"}, "description": {"en": "one or two sentences on what customers say", "ar": "the same in Arabic"}, "exclude": ["r3"]}.
        """;

    /// <summary>Names one group; <paramref name="personalValues"/> are masked (the requesters' names and email addresses).</summary>
    public async Task<VoiceThemeNaming> NameAsync(IReadOnlyList<GroupedIncident> group, IReadOnlyDictionary<Guid, string> types, IReadOnlyCollection<string> personalValues, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(types);
        var shown = group.OrderByDescending(r => r.CreatedAt).Take(MaxShown).OrderBy(r => r.CreatedAt).ToList();
        var refs = shown.Select((r, n) => (Ref: AiText.Ref('r', n), Record: r)).ToList();
        var listing = string.Join("\n\n", refs.Select(r =>
            $"{r.Ref} ({types.GetValueOrDefault(r.Record.Id, "record")}, {r.Record.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}): {AiText.Cut(r.Record.Title, 200)}\n{AiText.Cut(r.Record.Description ?? string.Empty, 300)}"));
        var result = await gateway.CompleteAsync(new AiRequest
        {
            Feature = AiFeatures.VoiceThemes,
            Instructions = Instructions,
            Inputs = [new AiInput("records", listing)],
            PersonalValues = personalValues,
            Json = true,
            MaxOutputTokens = 700,
            EntityType = "voice_theme",
            EntityId = shown[^1].Id.ToString(),
        }, cancellationToken).ConfigureAwait(false);
        var empty = new LocalizedText(null, null);
        if (!result.Succeeded)
        {
            return new VoiceThemeNaming(false, 0, empty, empty, [], result);
        }

        using var json = JsonDocument.Parse(result.Text!);
        var root = json.RootElement;
        var confidence = Math.Clamp(AiText.Number(root, "confidence") ?? 0, 0, 100);
        var excluded = AiText.Strings(root, "exclude").ToHashSet(StringComparer.Ordinal);
        var excludedIds = refs.Where(r => excluded.Contains(r.Ref)).Select(r => r.Record.Id).ToHashSet();
        var members = group.Where(r => !excludedIds.Contains(r.Id)).ToList();
        var title = Bilingual(root, "title", 300);
        var shared = AiText.Bool(root, "shared") && confidence >= MinimumConfidence && title.HasAnyValue;
        return new VoiceThemeNaming(shared, confidence, title, Bilingual(root, "description", 2000), members, result);
    }

    private static LocalizedText Bilingual(JsonElement root, string name, int max)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return new LocalizedText(null, null);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            return string.IsNullOrWhiteSpace(text) ? new LocalizedText(null, null)
                : AiText.ContainsArabic(text) ? new LocalizedText(null, AiText.Cut(text.Trim(), max)) : new LocalizedText(AiText.Cut(text.Trim(), max), null);
        }

        string? Part(string language) => AiText.Text(value, language) is { } t && t.Trim().Length > 0 ? AiText.Cut(t.Trim(), max) : null;
        return value.ValueKind == JsonValueKind.Object ? new LocalizedText(Part("en"), Part("ar")) : new LocalizedText(null, null);
    }
}
