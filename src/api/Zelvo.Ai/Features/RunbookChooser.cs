using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zelvo.Ai.Features;

/// <summary>An approved runbook the AI may choose (task R2).</summary>
/// <param name="Id">The runbook.</param>
/// <param name="Name">Its names.</param>
/// <param name="Description">What it fixes and when to use it.</param>
/// <param name="Inputs">Its inputs: key, type and whether each is required.</param>
public sealed record OfferedRunbook(Guid Id, string Name, string Description, IReadOnlyList<string> Inputs);

/// <summary>The AI's choice.</summary>
/// <param name="RunbookId">The runbook; null when none fits or there was no answer.</param>
/// <param name="Inputs">Input values it proposes, not checked yet.</param>
/// <param name="Confidence">In percent.</param>
/// <param name="Reason">Why.</param>
/// <param name="Call">The gateway's answer.</param>
public sealed record RunbookChoiceResult(Guid? RunbookId, JsonObject Inputs, int Confidence, string Reason, AiResult Call);

/// <summary>
/// Asks the AI, through the gateway (masked, guarded, AI log and audit), which of the approved
/// runbooks whose triggers match fits an incident or alert group (feature
/// <see cref="AiFeatures.RunbookSuggest"/>, decision 13 of the Phase 4 plan). It only names one of
/// them by reference with input values; it never writes steps, commands or code.
/// </summary>
public sealed class RunbookChooser(IAiGateway gateway)
{
    /// <summary>Lowest confidence kept.</summary>
    public const int MinimumConfidence = 60;

    /// <summary>Most runbooks offered at once.</summary>
    public const int MaxOffered = 20;

    private const string Instructions = """
        Task: runbookSuggest.
        The first data block describes an incident or a group of monitoring alerts; texts may be in English or Arabic, Modern Standard or Gulf dialect. The second lists approved runbooks, each with a reference such as r1, what it does and its inputs.
        Which one runbook, if any, is meant for exactly this situation? Choose none when you are not sure: a wrong runbook does harm.
        Propose a value for an input only when the first block states it. Never invent values, steps, commands or code, and never name people.
        Answer as JSON: {"runbook": "r1" or null, "inputs": {"key": "value"}, "confidence": 0 to 100, "reason": "one or two short sentences in LANGUAGE"}.
        """;

    /// <summary>Chooses for <paramref name="situation"/>; <paramref name="personalValues"/> are masked.</summary>
    public async Task<RunbookChoiceResult> ChooseAsync(
        string situation, IReadOnlyList<OfferedRunbook> offered, IReadOnlyCollection<string> personalValues, string entityType, Guid entityId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offered);
        var refs = offered.Take(MaxOffered).Select((r, n) => (Ref: AiText.Ref('r', n), Runbook: r)).ToList();
        var listing = new StringBuilder();
        foreach (var (reference, runbook) in refs)
        {
            listing.Append(reference).Append(": ").AppendLine(runbook.Name).AppendLine(AiText.Cut(runbook.Description, 600));
            listing.Append("Inputs: ").AppendLine(runbook.Inputs.Count == 0 ? "none" : string.Join("; ", runbook.Inputs)).AppendLine();
        }

        var result = await gateway.CompleteAsync(new AiRequest
        {
            Feature = AiFeatures.RunbookSuggest,
            Instructions = Instructions.Replace("LANGUAGE", AiText.LanguageName(AiText.LanguageOf(situation)), StringComparison.Ordinal),
            Inputs = [new AiInput("situation", AiText.Cut(situation, 6000)), new AiInput("runbooks", listing.ToString())],
            PersonalValues = personalValues,
            Json = true,
            MaxOutputTokens = 500,
            EntityType = entityType,
            EntityId = entityId.ToString(),
        }, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return new RunbookChoiceResult(null, [], 0, string.Empty, result);
        }

        using var json = JsonDocument.Parse(result.Text!);
        var root = json.RootElement;
        var confidence = Math.Clamp(AiText.Number(root, "confidence") ?? 0, 0, 100);
        var named = AiText.Text(root, "runbook");
        var chosen = confidence >= MinimumConfidence ? refs.FirstOrDefault(r => string.Equals(r.Ref, named, StringComparison.Ordinal)).Runbook : null;
        var inputs = root.TryGetProperty("inputs", out var values) && values.ValueKind == JsonValueKind.Object ? JsonObject.Create(values.Clone())! : [];
        return new RunbookChoiceResult(chosen?.Id, inputs, confidence, AiText.Cut(AiText.Text(root, "reason") ?? string.Empty, 1000), result);
    }
}
