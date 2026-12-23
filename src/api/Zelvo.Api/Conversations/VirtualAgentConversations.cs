using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Ai.Features;
using Zelvo.Api.Catalog;
using Zelvo.Api.Portal;
using Zelvo.Channels;
using Zelvo.Channels.Messaging;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Channels;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Licensing;
using Zelvo.Notifications;
using Zelvo.Tickets;

namespace Zelvo.Api.Conversations;

/// <summary>What became of a person's message in a conversation with the virtual agent.</summary>
internal enum TurnOutcome
{
    /// <summary>The virtual agent answered and keeps the conversation.</summary>
    Answered,

    /// <summary>A web chat joined the group's queue.</summary>
    Queued,

    /// <summary>A web chat with nobody online stays with the virtual agent; the person was offered to leave a message.</summary>
    Offline,

    /// <summary>A WhatsApp, SMS or Teams conversation became a ticket.</summary>
    Ticket,
}

/// <summary>
/// The virtual agent as one conversation service for every channel (module 23, task V1; product
/// owner decision 14 of the Phase 3 plan, built as recommended): the portal and chat widgets (also
/// in the installable web app), WhatsApp, SMS and Teams. It answers in the person's language from
/// published articles and, with module 23, from the cards and FAQs of services the person may see
/// and the status of the person's own tickets (the team, never the agent). People on WhatsApp and
/// SMS are known by their phone number and on Teams by the linked account; others are visitors.
/// At handover the member of staff gets the whole conversation and a summary of what was collected:
/// web chats join the group's queue (or, with nobody online, are left as an incident), WhatsApp,
/// SMS and Teams conversations become a ticket with the conversation, whose own conversation then
/// continues on that channel. Every answer is an AI call in the AI log (E4); handovers are audited.
/// </summary>
internal sealed partial class VirtualAgentConversations(
    IServiceProvider services, ZelvoDbContext db, Zelvo.Ai.Features.VirtualAgent assistant, IncidentIntake intake, ITenantContext tenant, IAuditLog audit,
    ChannelOptions options, TimeProvider time)
{
    /// <summary>Most of the person's own tickets the virtual agent sees.</summary>
    public const int TicketLimit = 10;

    /// <summary>Whether module 23 is in the license (FAQs, status, WhatsApp, SMS and Teams, requests and actions).</summary>
    public static bool ModuleLicensed(IServiceProvider services) =>
        services.GetService<ILicenseService>()?.IsModuleLicensed(LicensedModules.VirtualAgent) ?? true;

    /// <summary>Whether the AI feature <c>virtualAgent</c> is set up and within the limit.</summary>
    public static async Task<bool> FeatureAvailableAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        (await services.GetRequiredService<IAiGateway>().AvailabilityAsync(cancellationToken)).Any(a => a.Feature == AiFeatures.VirtualAgent && a.Available);

    /// <summary>
    /// Answers the person's newest message of <paramref name="session"/> (tracked). Saves. Task V2's
    /// requests and actions take the turn first while one is in progress.
    /// </summary>
    public async Task<TurnOutcome> AnswerAsync(ChatSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var history = await db.ChatMessages.AsNoTracking()
            .Where(m => m.SessionId == session.Id && (m.Sender == ChatSender.Visitor || m.Sender == ChatSender.Assistant) && m.Body != "")
            .OrderByDescending(m => m.Sequence).Take(Zelvo.Ai.Features.VirtualAgent.HistoryTurns).ToListAsync(cancellationToken);
        history.Reverse();
        var last = history.LastOrDefault(m => m.Sender == ChatSender.Visitor);
        var person = session.VisitorUserId is { } personId
            ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == personId && u.Status == UserStatus.Active, cancellationToken)
            : null;
        var state = ConversationState.Read(session.Collected);
        if (last?.Body is { } written && written.Count(char.IsLetter) >= 3)
        {
            // Answers follow the language the person writes in (LANG-10: Gulf dialect is Arabic too).
            session.Language = AiText.LanguageOf(written);
        }

        var module = ModuleLicensed(services);
        var scope = person is null ? CatalogScope.Visitor : await CatalogScope.OfUserAsync(db, person, cancellationToken);
        var language = session.Language;
        var flows = services.GetRequiredService<ConversationFlows>();

        // Task V2: a request or action in progress takes the person's answer; Zelvo asks, not the model.
        if (module && last is not null && await flows.ContinueAsync(this, session, state, person, last, cancellationToken) is { } handled)
        {
            session.Collected = state.Write();
            await db.SaveChangesAsync(cancellationToken);
            return handled;
        }

        var turns = history.Select(m => new VirtualAgentTurn(m.Sender == ChatSender.Visitor, m.Body)).ToList();
        var query = Zelvo.Ai.Features.VirtualAgent.QueryOf(turns);
        var found = module ? await ServiceGrounding.FindAsync(db, scope, query, state.Services, language, 3, cancellationToken) : [];
        var tickets = module && person is not null ? await TicketsOfAsync(person.Id, language, cancellationToken) : [];
        var actions = module ? await flows.OfferedActionsAsync(session, person, language, cancellationToken) : [];
        var (answer, _) = await assistant.AnswerAsync(new VirtualAgentContext
        {
            Conversation = turns,
            Language = language,
            Readers = scope.Readers,
            Known = person is not null,
            People = People(session, person),
            ChatId = session.Id.ToString(),
            Services = [.. found.Select(f => f.Grounding with { Requestable = ConversationFlows.MayRequestInConversation(f) })],
            Tickets = tickets.Select(t => t.Grounding).ToList(),
            StatusChecks = module && person is not null,
            Actions = [.. actions.Select(a => a.Grounding)],
            WithServices = module,
        }, cancellationToken);

        if (last is not null)
        {
            foreach (Match match in TicketNumber().Matches(last.Body))
            {
                if (tickets.Any(t => t.Grounding.Number == match.Value))
                {
                    state.AddTicket(match.Value);
                }
            }
        }

        var now = time.GetUtcNow();
        if (answer is not null)
        {
            foreach (var service in answer.Services)
            {
                state.AddService(service.Id);
            }

            if (answer.Summary is { } summary)
            {
                state.Summary = summary;
            }

            // When a request or action starts, Zelvo's own first question is the answer (one message, in order).
            var starting = !answer.Handover && module && (answer.RequestService is not null || answer.Action is not null);
            if (answer.Text.Length > 0 && !starting)
            {
                db.ChatMessages.Add(new ChatMessage
                {
                    SessionId = session.Id,
                    Sender = ChatSender.Assistant,
                    Body = IncidentIntake.Clean(answer.Text, ChatMessage.BodyMaxLength),
                    Citations = answer.Articles.Count == 0 ? null : [.. answer.Articles.Select(a => a.Id)],
                    ServiceCitations = answer.Services.Count == 0 ? null : [.. answer.Services.Select(s => s.Id)],
                    CreatedAt = now,
                });
                await SendAsync(session, WithSources(answer, language), cancellationToken);
            }

            // Task V2: the person wants to request a service or asks for an approved action.
            if (starting)
            {
                var started = answer.RequestService is { } serviceId
                    ? await flows.StartRequestAsync(this, session, state, person, found.First(f => f.Grounding.Id == serviceId).Service, cancellationToken)
                    : await flows.StartActionAsync(this, session, state, person, actions.First(a => a.Grounding.Reference == answer.Action).Action, cancellationToken);
                session.Collected = state.Write();
                await db.SaveChangesAsync(cancellationToken);
                return started;
            }
        }

        TurnOutcome outcome = TurnOutcome.Answered;
        if (answer is null || answer.Handover)
        {
            outcome = await HandOverAsync(session, state, person, answer is null, cancellationToken);
        }

        session.Collected = state.Write();
        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// Hands the conversation to a person: web chats join the group's queue when someone is online,
    /// else stay with a note offering a message; WhatsApp, SMS and Teams conversations become a
    /// ticket. Does not save.
    /// </summary>
    public async Task<TurnOutcome> HandOverAsync(ChatSession session, ConversationState state, UserAccount? person, bool aiFailed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(state);
        if (session.Channel != ConversationChannel.Web)
        {
            await TicketFromConversationAsync(session, state, person, cancellationToken);
            return TurnOutcome.Ticket;
        }

        if (session.GroupId is { } group && await Channels.ChatEndpoints.OnlineAsync(db, group, cancellationToken))
        {
            QueueWithSummary(session, state);
            return TurnOutcome.Queued;
        }

        if (aiFailed)
        {
            db.ChatMessages.Add(new ChatMessage
            {
                SessionId = session.Id,
                Sender = ChatSender.Assistant,
                Body = session.Language == LocalizedText.Arabic
                    ? "عذرًا، لا أستطيع الإجابة الآن، ولا يوجد موظف متاح حاليًا. يمكنكم ترك رسالة وسنعاود التواصل معكم."
                    : "Sorry, I cannot answer right now, and nobody is available at the moment. You can leave a message and we will get back to you.",
                CreatedAt = time.GetUtcNow(),
            });
        }

        return TurnOutcome.Offline;
    }

    /// <summary>A web chat joins its group's queue with the whole conversation and, for the agent, the summary.</summary>
    public void QueueWithSummary(ChatSession session, ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(session);
        var now = time.GetUtcNow();
        session.State = ChatState.Waiting;
        var summary = SummaryText(session, state);
        if (summary.Length > 0)
        {
            db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.System, Body = IncidentIntake.Clean(summary, ChatMessage.BodyMaxLength), Event = ChatEvents.Summary, CreatedAt = now });
        }

        db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.System, Body = string.Empty, Event = ChatEvents.Handover, CreatedAt = now });
        audit.Add(AuditCategory.Change, "channels.virtual-agent.handover", "chat_session", session.Id.ToString(), Details(session, null));
    }

    /// <summary>
    /// A WhatsApp, SMS or Teams conversation becomes an incident for the person (an account is made as
    /// the channel allows), with the summary and the whole conversation as its description; the
    /// conversation ends and the ticket's conversation continues on the channel (E3). Does not save
    /// the session; the ticket is saved in a transaction of its own.
    /// </summary>
    public async Task<Ticket> TicketFromConversationAsync(ChatSession session, ConversationState state, UserAccount? person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var channel = await db.MessagingChannels.SingleAsync(c => c.Id == session.MessagingChannelId, cancellationToken);
        var contact = session.MessagingContactId is { } contactId ? await db.MessagingContacts.SingleOrDefaultAsync(c => c.Id == contactId, cancellationToken) : null;
        var owned = db.Database.CurrentTransaction is null;
        await using var transaction = owned ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var requester = person is not null ? await db.Users.SingleAsync(u => u.Id == person.Id, cancellationToken) : await RequesterAsync(session, channel, contact, cancellationToken);
        var transcript = await db.ChatMessages.AsNoTracking().Where(m => m.SessionId == session.Id).OrderBy(m => m.Sequence).ToListAsync(cancellationToken);
        var first = transcript.FirstOrDefault(m => m.Sender == ChatSender.Visitor && m.Body.Length >= 3)?.Body;
        var title = first is null ? $"{channel.Name}: {session.VisitorName}" : MessagingIntake.TitleOf(first);
        var now = time.GetUtcNow();
        var ticket = await intake.CreateAsync(tenant.TenantId!.Value, new IncidentIntakeRequest(
            title, IncidentIntake.Clean(DescriptionOf(session, state, transcript), Ticket.DescriptionMaxLength),
            channel.Kind switch { MessagingKind.WhatsApp => TicketChannel.WhatsApp, MessagingKind.Sms => TicketChannel.Sms, _ => TicketChannel.Teams },
            requester.Id, CategoryId: channel.CategoryId, GroupId: channel.GroupId, MessagingContactId: contact?.Id), now, cancellationToken);
        session.TicketId = ticket.Id;
        session.VisitorUserId ??= requester.Id;
        if (contact is not null)
        {
            contact.UserId ??= requester.Id;
            contact.TicketId = ticket.Id;
        }

        await MoveFilesAsync(session, ticket, cancellationToken);
        db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.System, Body = ticket.Number, Event = ChatEvents.Ticket, CreatedAt = now });
        session.State = ChatState.Ended;
        session.EndedAt = now;
        session.EndedBy = ChatEndedBy.System;
        session.AnswerDueAt = null;
        audit.Add(AuditCategory.Change, "channels.virtual-agent.handover", "chat_session", session.Id.ToString(), Details(session, ticket));
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        // The received notification (B5) follows on the channel with the number; this tells the person a person takes over.
        await SendAsync(session, Term(session.Language, "assistant.handover"), cancellationToken);
        return ticket;
    }

    /// <summary>The incident's description from a conversation: the summary of what was collected, then the conversation.</summary>
    public string DescriptionOf(ChatSession session, ConversationState state, IReadOnlyList<ChatMessage> transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        var assistantName = session.Language == LocalizedText.Arabic ? "المساعد الافتراضي" : "Virtual agent";
        var conversation = string.Join("\n\n", transcript.Where(m => m.Sender is ChatSender.Visitor or ChatSender.Assistant or ChatSender.Agent && m.Body.Length > 0)
            .Select(m => (m.Sender == ChatSender.Visitor ? session.VisitorName : m.Sender == ChatSender.Assistant ? assistantName : session.Language == LocalizedText.Arabic ? "الموظف" : "Agent") + ": " + m.Body));
        var summary = SummaryText(session, state);
        return summary.Length == 0 ? conversation : $"{summary}\n\n{conversation}";
    }

    /// <summary>
    /// The summary for staff at handover, in the conversation's language: what the person needs (the
    /// virtual agent's sentence), the services discussed, the person's own tickets they mentioned,
    /// the request filled in so far (task V2) and the files sent.
    /// </summary>
    public string SummaryText(ChatSession session, ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(state);
        var ar = session.Language == LocalizedText.Arabic;
        var lines = new List<string>();
        if (state.Summary is { Length: > 0 } summary)
        {
            lines.Add((ar ? "ملخص المساعد الافتراضي: " : "Virtual agent's summary: ") + summary);
        }

        if (state.Services.Count > 0)
        {
            var names = db.CatalogServices.AsNoTracking().Where(s => state.Services.Contains(s.Id)).Select(s => new { s.Id, s.Code, s.Name }).ToList()
                .OrderBy(s => state.Services.IndexOf(s.Id)).Select(s => $"{s.Code} {s.Name.Get(session.Language) ?? s.Name.En ?? s.Name.Ar}");
            lines.Add((ar ? "الخدمات: " : "Services: ") + string.Join(ar ? "، " : ", ", names));
        }

        if (state.Tickets.Count > 0)
        {
            lines.Add((ar ? "الطلبات المذكورة: " : "Tickets mentioned: ") + string.Join(ar ? "، " : ", ", state.Tickets));
        }

        if (services.GetRequiredService<ConversationFlows>().DraftSummary(session, state) is { Length: > 0 } draft)
        {
            lines.Add(draft);
        }

        if (state.Files > 0)
        {
            lines.Add((ar ? "الملفات المرسلة: " : "Files sent: ") + state.Files.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return lines.Count == 0 ? string.Empty : string.Join("\n", lines);
    }

    /// <summary>Moves the files of a chat to <paramref name="ticket"/> (no comment: they come with the description).</summary>
    public async Task MoveFilesAsync(ChatSession session, Ticket ticket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ticket);
        foreach (var file in await db.TicketAttachments.Where(a => a.ChatSessionId == session.Id && a.TicketId == null).ToListAsync(cancellationToken))
        {
            file.TicketId = ticket.Id;
        }
    }

    /// <summary>Sends <paramref name="text"/> to the person on WhatsApp, SMS or Teams (web chats read the chat). Does not save.</summary>
    public async Task SendAsync(ChatSession session, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Channel == ConversationChannel.Web || session.MessagingContactId is not { } contactId)
        {
            return;
        }

        var contact = await db.MessagingContacts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contactId, cancellationToken);
        if (contact is null)
        {
            return;
        }

        db.ChannelMessages.Add(new ChannelMessage
        {
            TenantId = contact.TenantId,
            ChannelId = contact.ChannelId,
            ContactId = contact.Id,
            Direction = MessageDirection.Out,
            Kind = ChannelMessageKind.Text,
            Address = contact.Address,
            Text = text.Length <= ChannelMessage.TextMaxLength ? text : text[..ChannelMessage.TextMaxLength],
            Language = session.Language,
            Status = ChannelMessageStatus.Pending,
            NextAttemptAt = time.GetUtcNow(),
        });
    }

    /// <summary>Adds a message of the virtual agent to the conversation and sends it on its channel. Does not save.</summary>
    public async Task SayAsync(ChatSession session, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.Assistant, Body = IncidentIntake.Clean(text, ChatMessage.BodyMaxLength), CreatedAt = time.GetUtcNow() });
        await SendAsync(session, text, cancellationToken);
    }

    /// <summary>
    /// Task V2: tells the person in their conversation how an action a member of staff decided ended
    /// (<paramref name="result"/> null: it was rejected). Saves.
    /// </summary>
    public async Task ToldAsync(Data.Mcp.McpAction action, Data.Mcp.VirtualAgentAction definition, ActionResult? result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(definition);
        var session = action.ChatSessionId is { } id ? await db.ChatSessions.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) : null;
        if (session is null)
        {
            return;
        }

        var name = definition.Name.Get(session.Language) ?? definition.Name.En ?? definition.Name.Ar ?? definition.Key;
        await SayAsync(session, result is null ? Term(session.Language, "assistant.action-rejected").Replace("{action}", name, StringComparison.Ordinal)
            : ConversationFlows.ResultText(session.Language, name, result), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>A Zelvo term in <paramref name="language"/> (Zelvo.Notifications' texts).</summary>
    public static string Term(string language, string key) => NotificationTexts.For(language).Terms.GetValueOrDefault(key) ?? key;

    /// <summary>The web app's address of a page, in <paramref name="language"/>.</summary>
    public string PageUrl(string language, string path) => new Uri(options.WebUrl, $"{language}{path}").AbsoluteUri;

    /// <summary>Names and addresses of the person, masked before anything reaches the AI provider.</summary>
    public static IReadOnlyCollection<string> People(ChatSession session, UserAccount? person)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new[] { session.VisitorName, session.VisitorEmail, person?.DisplayName, person?.Email, person?.Phone, person?.EmployeeId }
            .Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The person's own tickets as D2's My tickets shows them (newest change first; parts of bundles, problems and changes left out).</summary>
    public async Task<List<PersonTicket>> TicketsOfAsync(Guid personId, string language, CancellationToken cancellationToken)
    {
        var rows = await db.Tickets.AsNoTracking().Include(t => t.Voice)
            .Where(t => t.RequesterId == personId && !(t.Type == TicketType.ServiceRequest && t.ParentId != null)
                && t.Type != TicketType.Problem && t.Type != TicketType.Change && t.AnonymisedAt == null)
            .OrderByDescending(t => t.UpdatedAt).Take(TicketLimit).ToListAsync(cancellationToken);
        var context = await PortalTicketContext.LoadAsync(db, rows, cancellationToken);
        var result = new List<PersonTicket>();
        foreach (var row in rows)
        {
            var portal = context.From(row);
            var step = portal.Progress.Steps.Count > portal.Progress.Current ? portal.Progress.Steps[portal.Progress.Current] : null;
            var status = row.State == TicketState.OnHold && row.OnHoldReason == OnHoldReason.AwaitingRequester
                ? Status(language, "waiting")
                : step?.Name is { } name ? In(name, language) ?? row.State.ToString() : Status(language, step?.Key ?? "handling");
            var team = portal.Team is { } group ? In(group.Name, language) : null;
            var kind = portal.RecordType is { } type ? In(type.Name, language) ?? type.Key : Kind(language, row.Type);
            result.Add(new PersonTicket(row.Id, new GroundingTicket(row.Number, row.Title, kind, status, team, row.UpdatedAt)));
        }

        return result;
    }

    // Answers on WhatsApp, SMS and Teams carry the links of the articles and services they used.
    private string WithSources(VirtualAgentAnswer answer, string language)
    {
        var builder = new StringBuilder(answer.Text);
        if (answer.Articles.Count > 0 || answer.Services.Count > 0)
        {
            builder.Append("\n\n").Append(Term(language, "assistant.sources"));
            foreach (var article in answer.Articles)
            {
                builder.Append('\n').Append(article.Number).Append(": ").Append(PageUrl(language, $"/help/articles/{article.Id}"));
            }

            foreach (var service in answer.Services)
            {
                builder.Append('\n').Append(service.Name).Append(": ").Append(PageUrl(language, $"/catalog/{service.Id}"));
            }
        }

        return builder.ToString();
    }

    // A requester for a visitor of a messaging channel that accepts anyone (E3's rule): by phone, or by the Teams email.
    private async Task<UserAccount> RequesterAsync(ChatSession session, MessagingChannel channel, MessagingContact? contact, CancellationToken cancellationToken)
    {
        if (channel.Kind == MessagingKind.Teams)
        {
            var email = session.VisitorEmail;
            var existing = await ContactAccounts.FindByEmailAsync(db, email, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            var created = await ContactAccounts.CreateAsync(db, email, session.VisitorName, session.Language, channel.ClientId, cancellationToken);
            audit.Add(AuditCategory.Create, "channels.messaging.requester-created", "user", created.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["channelId"] = channel.Id.ToString(), ["kind"] = channel.Kind.ToString() });
            return created;
        }

        var phone = contact?.Address ?? throw new InvalidOperationException("The conversation has no number.");
        var found = await ContactAccounts.FindByPhoneAsync(db, phone, cancellationToken);
        if (found is not null)
        {
            return found;
        }

        var account = await ContactAccounts.CreateForPhoneAsync(db, phone, session.VisitorName, session.Language, channel.ClientId, cancellationToken);
        audit.Add(AuditCategory.Create, "channels.messaging.requester-created", "user", account.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["channelId"] = channel.Id.ToString(), ["kind"] = channel.Kind.ToString() });
        return account;
    }

    private static Dictionary<string, object?> Details(ChatSession session, Ticket? ticket) => new(StringComparer.Ordinal)
    {
        ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["channel"] = session.Channel.ToString(),
            ["ticketId"] = ticket?.Id.ToString(),
            ["ticketNumber"] = ticket?.Number,
        },
    };

    private static string? In(Conventions.LocalizedTextDto text, string language) =>
        (language == LocalizedText.Arabic ? text.Ar ?? text.En : text.En ?? text.Ar) is { Length: > 0 } value ? value : null;

    private static string Status(string language, string key) => (language == LocalizedText.Arabic, key) switch
    {
        (true, "received") => "تم الاستلام",
        (true, "resolved") => "تم الحل",
        (true, "closed") => "مغلق",
        (true, "waiting") => "بانتظار ردكم",
        (true, _) => "قيد المعالجة",
        (false, "received") => "received",
        (false, "resolved") => "resolved",
        (false, "closed") => "closed",
        (false, "waiting") => "waiting for your reply",
        _ => "being handled",
    };

    private static string Kind(string language, TicketType type) => (language == LocalizedText.Arabic, type) switch
    {
        (true, TicketType.Incident) => "بلاغ",
        (true, TicketType.ServiceRequest) => "طلب خدمة",
        (true, TicketType.Complaint) => "شكوى",
        (true, TicketType.Inquiry) => "استفسار",
        (true, TicketType.Suggestion) => "اقتراح",
        (true, _) => "طلب",
        (false, TicketType.ServiceRequest) => "service request",
        (false, _) => type.ToString().ToLowerInvariant(),
    };

    /// <summary>Ticket numbers such as INC-000123.</summary>
    [GeneratedRegex(@"\b[A-Z][A-Z0-9]{0,9}-\d{6,}\b", RegexOptions.CultureInvariant)]
    internal static partial Regex TicketNumber();
}

/// <summary>One of the person's own tickets for the virtual agent.</summary>
internal sealed record PersonTicket(Guid Id, GroundingTicket Grounding);
