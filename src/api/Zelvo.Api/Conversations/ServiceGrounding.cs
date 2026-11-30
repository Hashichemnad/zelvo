using Zelvo.Ai.Features;
using Zelvo.Api.Catalog;
using Zelvo.Data;
using Zelvo.Data.Catalog;
using Zelvo.Data.Localization;

namespace Zelvo.Api.Conversations;

/// <summary>A published service found for the conversation, with what the virtual agent is given.</summary>
internal sealed record FoundService(PublishedService Service, GroundingService Grounding);

/// <summary>
/// Services whose cards and FAQs ground the virtual agent's answers (task V1): only listed services
/// the person may see (C2's access rules, the same as the catalog and search: hidden services are
/// never sent to the model or cited), matched by English and Arabic word forms against their name,
/// summary, keywords and FAQ, plus the services already discussed in the conversation.
/// </summary>
internal static class ServiceGrounding
{
    /// <summary>Most FAQ entries given per service.</summary>
    public const int FaqLimit = 10;

    public static async Task<List<FoundService>> FindAsync(
        ZelvoDbContext db, CatalogScope scope, string query, IReadOnlyList<Guid> discussed, string language, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(discussed);
        var visible = await PublishedServices.VisibleAsync(db, scope, cancellationToken);
        var words = AiText.Words(query);
        var scored = visible
            .Select(s => (Service: s, Score: AiText.Overlap(words, AiText.Words(Text(s)))))
            .Where(s => s.Score > 0)
            .OrderByDescending(s => s.Score).Take(limit).Select(s => s.Service).ToList();
        // Follow-up questions about a service named earlier still have its card.
        foreach (var id in discussed.Reverse())
        {
            if (scored.Count >= limit + 1)
            {
                break;
            }

            if (scored.All(s => s.Service.Id != id) && visible.FirstOrDefault(v => v.Service.Id == id) is { } earlier)
            {
                scored.Add(earlier);
            }
        }

        return [.. scored.Select(s => new FoundService(s, Grounding(s, language)))];
    }

    /// <summary>What the virtual agent is given of a service, in <paramref name="language"/>.</summary>
    public static GroundingService Grounding(PublishedService service, string language)
    {
        ArgumentNullException.ThrowIfNull(service);
        var card = service.Card;
        var name = card.Name.Get(language) ?? card.Name.En ?? card.Name.Ar ?? service.Service.Name.Get(language) ?? service.Service.Code;
        var summary = card.Summary.Get(language) ?? card.Summary.En ?? card.Summary.Ar ?? string.Empty;
        if (service.Service.State == ServiceState.Suspended
            && (service.Service.SuspendedMessage.Get(language) ?? service.Service.SuspendedMessage.En ?? service.Service.SuspendedMessage.Ar) is { } suspended)
        {
            summary = $"{summary} (suspended: {suspended})".Trim();
        }

        // Module 2: the virtual agent answers about a service from its FAQ, steps, fees and required documents.
        string? In(LocalizedText text) => text.Get(language) ?? text.En ?? text.Ar;
        var ar = language == LocalizedText.Arabic;
        var facts = new List<string>();
        if (card.Fee.Paid && card.Fee.AmountAed is { } amount)
        {
            var notes = In(card.Fee.Notes);
            facts.Add((ar ? "الرسوم: " : "Fee: ") + $"AED {amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}" + (notes is null ? string.Empty : $" ({notes})"));
        }
        else
        {
            facts.Add(ar ? "الرسوم: بدون رسوم" : "Fee: none");
        }

        if (card.Days is { } days)
        {
            facts.Add(ar ? $"مدة الإنجاز: {days} أيام عمل" : $"Delivery: {days} working days");
        }

        if (card.Steps.Count > 0)
        {
            facts.Add((ar ? "الخطوات: " : "Steps: ") + string.Join(ar ? "، " : ", ", card.Steps.Select(st => In(st.Name)).OfType<string>()));
        }

        if (card.Documents.Count > 0)
        {
            facts.Add((ar ? "المستندات: " : "Documents: ") + string.Join(ar ? "، " : ", ",
                card.Documents.Select(d => In(d.Name) is { } n ? (d.Required ? n : n + (ar ? " (اختياري)" : " (optional)")) : null).OfType<string>()));
        }

        summary = string.Join("\n", new[] { summary }.Concat(facts).Where(f => f.Length > 0));
        var faq = card.Faq.Take(FaqLimit)
            .Select(f => (Question: f.Question.Get(language) ?? f.Question.En ?? f.Question.Ar ?? string.Empty, Answer: f.Answer.Get(language) ?? f.Answer.En ?? f.Answer.Ar ?? string.Empty))
            .Where(f => f.Question.Length > 0 && f.Answer.Length > 0).ToList();
        return new GroundingService(service.Service.Id, service.Service.Code, name, AiText.Cut(summary, 1500), faq);
    }

    private static string Text(PublishedService s) =>
        string.Join(' ', new[] { s.Card.Name.En, s.Card.Name.Ar, s.Service.Name.En, s.Service.Name.Ar, s.Card.Summary.En, s.Card.Summary.Ar, s.Service.Code }
            .Concat(s.Card.Keywords).Concat(s.Card.Faq.SelectMany(f => new[] { f.Question.En, f.Question.Ar })).Where(t => !string.IsNullOrEmpty(t)));
}
