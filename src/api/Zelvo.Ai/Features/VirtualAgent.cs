using System.Text;
using System.Text.Json;
using Zelvo.Data.Localization;

namespace Zelvo.Ai.Features;

/// <summary>One turn of a chat with the virtual agent.</summary>
/// <param name="FromPerson">Written by the person (else by the virtual agent).</param>
/// <param name="Text">The message.</param>
public sealed record VirtualAgentTurn(bool FromPerson, string Text);

/// <summary>A published service the person may see, with its card's FAQs (task V1).</summary>
/// <param name="Id">The service.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name in the conversation's language.</param>
/// <param name="Summary">Its summary.</param>
/// <param name="Faq">Questions and answers of its card.</param>
/// <param name="Requestable">Task V2: the person may request it in the conversation.</param>
public sealed record GroundingService(Guid Id, string Code, string Name, string Summary, IReadOnlyList<(string Question, string Answer)> Faq, bool Requestable = false);

/// <summary>One of the person's own tickets, as D2's My tickets shows it: the team, never the agent (task V1).</summary>
/// <param name="Number">Its number.</param>
/// <param name="Title">Its title.</param>
/// <param name="Kind">Record type (incident, service request, …) in the conversation's language.</param>
/// <param name="Status">Where it is (received, being handled, resolved, closed; or the service's step).</param>
/// <param name="Team">The team that has it.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record GroundingTicket(string Number, string Title, string Kind, string Status, string? Team, DateTimeOffset UpdatedAt);

/// <summary>An action the virtual agent may offer the person (task V2), by reference.</summary>
/// <param name="Reference">Its reference in the data block (<c>a1</c>).</param>
/// <param name="Name">Its name in the conversation's language.</param>
/// <param name="Description">What it does.</param>
public sealed record GroundingAction(string Reference, string Name, string Description);

/// <summary>What the virtual agent knows for one turn (task V1).</summary>
public sealed record VirtualAgentContext
{
    /// <summary>The conversation so far, oldest first.</summary>
    public required IReadOnlyList<VirtualAgentTurn> Conversation { get; init; }

    /// <summary>The conversation's language: the answer is written in it.</summary>
    public required string Language { get; init; }

    /// <summary>The person's search readers (visitors: public only).</summary>
    public required IReadOnlyList<string> Readers { get; init; }

    /// <summary>The person is known (signed in, or known by their verified phone or Teams account).</summary>
    public bool Known { get; init; }

    /// <summary>Names and addresses to mask.</summary>
    public IReadOnlyCollection<string> People { get; init; } = [];

    /// <summary>The chat, for the AI log.</summary>
    public required string ChatId { get; init; }

    /// <summary>Services the person may see that match their words, with FAQs.</summary>
    public IReadOnlyList<GroundingService> Services { get; init; } = [];

    /// <summary>The person's own tickets (known people only).</summary>
    public IReadOnlyList<GroundingTicket> Tickets { get; init; } = [];

    /// <summary>Whether status checks are possible at all (known people; module 23).</summary>
    public bool StatusChecks { get; init; }

    /// <summary>Task V2: actions the person may ask for.</summary>
    public IReadOnlyList<GroundingAction> Actions { get; init; } = [];

    /// <summary>Whether to look for knowledge articles (always) and services (module 23).</summary>
    public bool WithServices { get; init; }
}

/// <summary>What the virtual agent answers.</summary>
/// <param name="Text">The answer, in the chat's language.</param>
/// <param name="Articles">The articles it answered from.</param>
/// <param name="Handover">It wants a person to take over (the person asked, or it cannot help).</param>
/// <param name="CallId">The AI call.</param>
public sealed record VirtualAgentAnswer(string Text, IReadOnlyList<GroundingArticle> Articles, bool Handover, long? CallId)
{
    /// <summary>Task V1: the services whose cards it answered from.</summary>
    public IReadOnlyList<GroundingService> Services { get; init; } = [];

    /// <summary>Task V1: one sentence on what the person needs, for the agent at handover.</summary>
    public string? Summary { get; init; }

    /// <summary>Task V2: the person wants to request this service (one of <see cref="VirtualAgentContext.Services"/>).</summary>
    public Guid? RequestService { get; init; }

    /// <summary>Task V2: the person asks for this action (its reference).</summary>
    public string? Action { get; init; }
}

/// <summary>
/// The virtual agent (module 9, task E5; module 23, tasks V1 and V2). It answers only from
/// published knowledge articles the person may read (external ones for visitors) and, from V1,
/// the cards and FAQs of services the person may see and the status of the person's own tickets
/// (with the team, never the agent), in the conversation's language, and hands over to a person
/// when asked, when the person is frustrated, or when it cannot help. It never changes anything
/// itself: catalog requests and approved actions (V2) are carried out by Zelvo after the person
/// confirmed, never by the model. When the tenant turned on tools of its own MCP servers (task
/// E6), it may use the read-only ones to look things up; a tool that changes data is never run from
/// the chat.
/// </summary>
public sealed class VirtualAgent(IAiGateway gateway, KnowledgeGrounding knowledge, IAiToolRunner tools)
{
    /// <summary>How many earlier turns are sent.</summary>
    public const int HistoryTurns = 12;

    /// <summary>Answers the person's last turn (task E5's form, without services or tickets).</summary>
    public Task<(VirtualAgentAnswer? Answer, string? ErrorCode)> AnswerAsync(
        IReadOnlyList<VirtualAgentTurn> conversation, string language, IReadOnlyList<string> readers, bool signedIn,
        IReadOnlyCollection<string> people, string chatId, CancellationToken cancellationToken) =>
        AnswerAsync(new VirtualAgentContext { Conversation = conversation, Language = language, Readers = readers, Known = signedIn, People = people, ChatId = chatId }, cancellationToken);

    /// <summary>The person's recent words, newest first, for finding articles and services.</summary>
    public static string QueryOf(IReadOnlyList<VirtualAgentTurn> conversation) =>
        string.Join(' ', (conversation ?? []).Where(t => t.FromPerson).Reverse().Take(3).Select(t => t.Text));

    /// <summary>Answers the person's last turn; null with an error code when the AI cannot answer.</summary>
    public async Task<(VirtualAgentAnswer? Answer, string? ErrorCode)> AnswerAsync(VirtualAgentContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var turns = context.Conversation.TakeLast(HistoryTurns).ToList();
        while (turns.Count > 0 && !turns[0].FromPerson)
        {
            turns.RemoveAt(0);
        }

        if (turns.Count == 0 || !turns[^1].FromPerson)
        {
            return (null, "nothing-to-answer");
        }

        var language = context.Language;
        var articles = await knowledge.FindAsync(QueryOf(turns), context.Readers, externalOnly: !context.Known, language, 3, cancellationToken).ConfigureAwait(false);
        var services = context.Services;
        var inputs = new List<AiInput> { new("knowledge-articles", KnowledgeGrounding.Block(articles)) };
        var extra = new StringBuilder();
        if (context.WithServices)
        {
            inputs.Add(new AiInput("services", ServicesBlock(services)));
            extra.AppendLine("You may also answer from the services in the data block named services: each starts with its reference (s1, s2, …), then its code, name, summary and its questions and answers. Answer questions about a service only from its entry.");
        }

        if (context.StatusChecks)
        {
            inputs.Add(new AiInput("my-tickets", TicketsBlock(context.Tickets)));
            extra.AppendLine("The data block named my-tickets lists the person's own tickets with their status and the team that has them. When the person asks where a ticket of theirs stands, answer from it; never name a member of staff, and never mention tickets that are not listed.");
        }
        else
        {
            extra.AppendLine("You cannot see the person's tickets: if they ask about one, say they can follow it in the portal under My tickets, or offer to pass the chat to a person.");
        }

        var requestable = services.Where(s => s.Requestable).ToList();
        if (requestable.Count > 0)
        {
            extra.AppendLine("When the person clearly wants to request one of the services marked requestable, set request to its reference: Zelvo will then ask the questions of the service's form one by one. Do not ask them yourself.");
        }

        if (context.Actions.Count > 0)
        {
            inputs.Add(new AiInput("actions", string.Join("\n", context.Actions.Select(a => $"{a.Reference}: {a.Name}: {a.Description}"))));
            extra.AppendLine("The data block named actions lists what Zelvo can do for the person. When the person clearly asks for one, set action to its reference: Zelvo will then ask for what it needs and for confirmation. Never say it is done.");
        }

        var request = new AiRequest
        {
            Feature = AiFeatures.VirtualAgent,
            Instructions = $$"""
                Task: virtualAgent.
                You are the virtual agent of a service desk, chatting with a person in its portal, chat window, WhatsApp, text messages or Microsoft Teams. The person may write in English or Arabic, Modern Standard or Gulf dialect.
                Answer only from the knowledge articles in the data block named knowledge-articles; each starts with its number. Do not use other knowledge, do not guess, and never say you did something: you cannot create, change or look up tickets or accounts yourself.
                {{extra.ToString().TrimEnd()}}
                If the data does not answer the question, say so in one sentence and offer to pass the conversation to a person. Set handover to true when the person asks for a person, sounds frustrated, or needs something the data does not cover; then also give summary: one sentence, in English, on what the person needs, for the member of staff who takes over.
                Reply in {{AiText.LanguageName(language)}}, briefly (at most 120 words), politely and formally.
                Answer as JSON: {"answer": "your reply", "articles": ["numbers of the articles you used"], "services": ["references of the services you used"], "handover": false, "summary": null, "request": null, "action": null}.
                """,
            Conversation = [.. turns.Select(t => new AiMessage(t.FromPerson ? AiRole.User : AiRole.Assistant, t.Text))],
            Inputs = inputs,
            PersonalValues = context.People,
            Json = true,
            MaxOutputTokens = 700,
            EntityType = "chat",
            EntityId = context.ChatId,
        };

        AiResult result;
        if ((await tools.ToolsAsync(cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            var run = await tools.RunAsync(new AiRequest
            {
                Feature = request.Feature,
                Instructions = request.Instructions + "\nWhen you answer, your JSON object may also carry \"articles\", \"services\", \"handover\" and \"summary\" as above. You cannot use tools that change data: when the person needs one, set handover to true.",
                Conversation = request.Conversation,
                Inputs = request.Inputs,
                PersonalValues = request.PersonalValues,
                Json = true,
                MaxOutputTokens = request.MaxOutputTokens,
                EntityType = request.EntityType,
                EntityId = request.EntityId,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (run.ApprovalNeeded is not null)
            {
                // A change in another system needs a person: hand over, never run it from the chat.
                return (new VirtualAgentAnswer(
                    language == LocalizedText.Arabic ? "يحتاج هذا الطلب إلى أحد الموظفين، وسأحوّل المحادثة إليه." : "This needs a member of staff; I will pass the chat on.",
                    [], true, run.Result.CallId) { Summary = "The person asked for a change in another system." }, null);
            }

            if (run.Answer is null)
            {
                return (null, run.Result.Succeeded ? "no-answer" : run.Result.ErrorCode);
            }

            result = run.Result;
        }
        else
        {
            result = await gateway.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return (null, result.ErrorCode);
            }
        }

        using var json = JsonDocument.Parse(result.Text!);
        var root = json.RootElement;
        var handover = AiText.Bool(root, "handover");
        var text = AiText.Text(root, "answer");
        var requested = ServiceOf(services, AiText.Text(root, "request"));
        var action = AiText.Text(root, "action") is { } a && context.Actions.Any(x => x.Reference == a) ? a : null;
        if (text is null && !handover && requested is null && action is null)
        {
            return (null, "invalid-json");
        }

        var used = AiText.Strings(root, "articles");
        var usedServices = AiText.Strings(root, "services").Select(r => ServiceOf(services, r)).OfType<GroundingService>().Distinct().ToList();
        return (new VirtualAgentAnswer(
            text ?? (handover ? (language == LocalizedText.Arabic ? "سأحوّل المحادثة إلى أحد الموظفين." : "I will pass you to a member of staff.") : string.Empty),
            [.. articles.Where(a => used.Contains(a.Number, StringComparer.OrdinalIgnoreCase))], handover, result.CallId)
        {
            Services = usedServices,
            Summary = AiText.Text(root, "summary") is { } summary ? AiText.Cut(summary, 300) : null,
            RequestService = requested is { Requestable: true } ? requested.Id : null,
            Action = action,
        }, null);
    }

    /// <summary>The service a reference (<c>s1</c>) names.</summary>
    private static GroundingService? ServiceOf(IReadOnlyList<GroundingService> services, string? reference) =>
        reference is { Length: > 1 } && (reference[0] is 's' or 'S') && int.TryParse(reference.AsSpan(1), out var n) && n >= 1 && n <= services.Count ? services[n - 1] : null;

    /// <summary>The services as one data block, by reference.</summary>
    public static string ServicesBlock(IReadOnlyList<GroundingService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Count == 0)
        {
            return "(no services found)";
        }

        var builder = new StringBuilder();
        for (var i = 0; i < services.Count; i++)
        {
            var s = services[i];
            builder.Append('s').Append(i + 1).Append(": ").Append(s.Code).Append(": ").Append(s.Name).Append(s.Requestable ? " (requestable)" : string.Empty).Append('\n');
            if (s.Summary.Length > 0)
            {
                builder.Append(s.Summary).Append('\n');
            }

            foreach (var (question, answer) in s.Faq.Take(10))
            {
                builder.Append("Q: ").Append(question).Append("\nA: ").Append(answer).Append('\n');
            }

            builder.Append('\n');
        }

        return AiText.Cut(builder.ToString().TrimEnd(), 12_000);
    }

    /// <summary>The person's tickets as one data block.</summary>
    public static string TicketsBlock(IReadOnlyList<GroundingTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        return tickets.Count == 0 ? "(the person has no tickets)" : string.Join("\n", tickets.Select(t =>
            $"{t.Number}: {t.Title} ({t.Kind}): {t.Status}{(t.Team is null ? string.Empty : $", with the team {t.Team}")}, last changed {t.UpdatedAt:yyyy-MM-dd}"));
    }
}
