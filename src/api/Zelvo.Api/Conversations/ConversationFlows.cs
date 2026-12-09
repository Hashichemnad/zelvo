using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai.Features;
using Zelvo.Api.Catalog;
using Zelvo.Api.Identity;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Catalog;
using Zelvo.Data.Channels;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Mcp;
using Zelvo.Data.Notifications;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Tickets.Forms;

namespace Zelvo.Api.Conversations;

/// <summary>An action offered to the person in this conversation, with its reference for the model.</summary>
internal sealed record OfferedAction(VirtualAgentAction Action, GroundingAction Grounding);

/// <summary>
/// The virtual agent's two guided flows (module 23, task V2), driven by Zelvo, never by the model:
/// <list type="bullet">
/// <item><b>Catalog requests by conversation.</b> When the person wants a service the model found
/// (one they may see and request), Zelvo asks the C1 form's questions one at a time, with the form's
/// rules applied after each answer and every answer checked by the form engine on the server;
/// choices are numbered, documents and file fields are files sent in the web chat, and a summary
/// is confirmed before C4's <see cref="ServiceRequestCreator"/> raises the request for the person.
/// Fields a conversation cannot fill (signatures, tables, people, locations, configuration items;
/// files on WhatsApp, SMS and Teams) send a link to the full form.</item>
/// <item><b>Approved actions</b> (decision 15). Only actions administrators listed, offered only to
/// people who may ask; their inputs asked one at a time; on WhatsApp, SMS and Teams a sensitive
/// action first needs a one-time code sent to the person's email; then, as the action says,
/// nothing more, the person's yes, or the person's yes and a member of staff's approval in AI
/// approvals (E6).</item>
/// </list>
/// The person can say "cancel" at any time.
/// </summary>
internal sealed class ConversationFlows(
    IServiceProvider services, ZelvoDbContext db, CurrentUser user, IAuditLog audit, NotificationComposer composer, TimeProvider time)
{
    /// <summary>How long a one-time code works.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Wrong codes before the action stops.</summary>
    public const int MaxCodeAttempts = 5;

    private static readonly string[] Yes = ["yes", "y", "ok", "okay", "confirm", "sure", "send", "نعم", "اي", "إي", "ايه", "ايوه", "أيوه", "أكيد", "اكيد", "تمام", "موافق", "أرسل", "ارسل"];
    private static readonly string[] No = ["no", "n", "nope", "لا", "كلا", "لأ"];
    private static readonly string[] Cancel = ["cancel", "stop", "quit", "إلغاء", "الغاء", "ألغ", "الغ", "توقف", "وقف"];
    private static readonly string[] Skip = ["skip", "none", "-", "تخطي", "تخطى", "تجاوز", "لا يوجد"];

    /// <summary>Field types a conversation can ask; others send the full form's link (files only in web chats).</summary>
    private static readonly FieldType[] Conversational = [FieldType.Text, FieldType.RichText, FieldType.Number, FieldType.Date, FieldType.Dropdown, FieldType.Radio, FieldType.Checkbox];

    // --- Catalog requests by conversation ---

    /// <summary>
    /// Whether <paramref name="found"/> can be requested from this conversation: single active
    /// services (visitors are then asked to sign in; bundles have the full form).
    /// </summary>
    public static bool MayRequestInConversation(FoundService found) =>
        found?.Service.Service.State == ServiceState.Active && found.Service.Card.Kind == ServiceKind.Service;

    /// <summary>Starts the request of <paramref name="service"/>: the first question, or the link to the full form. Does not save.</summary>
    public async Task<TurnOutcome> StartRequestAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, PublishedService service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(service);
        var language = session.Language;
        var name = NameOf(service, language);
        var formUrl = conversations.PageUrl(language, $"/catalog/{service.Service.Id}/request");
        if (person is null)
        {
            await conversations.SayAsync(session, T(language, "assistant.request-sign-in").Replace("{service}", name, StringComparison.Ordinal).Replace("{url}", formUrl, StringComparison.Ordinal), cancellationToken);
            return TurnOutcome.Answered;
        }

        var form = service.Card.FormId is { } formId ? await FormResolver.PublishedAsync(db, formId, cancellationToken) : null;
        if (service.Card.FormId is not null && form is null || !Fits(session, service.Card, form))
        {
            await conversations.SayAsync(session, T(language, "assistant.request-form").Replace("{service}", name, StringComparison.Ordinal).Replace("{url}", formUrl, StringComparison.Ordinal), cancellationToken);
            return TurnOutcome.Answered;
        }

        var draft = new RequestDraft { ServiceId = service.Service.Id, FormVersionId = form?.Version.Id };
        if (form is not null)
        {
            // Profile defaults (department, phone, …) are answers already.
            foreach (var (key, value) in await FormResolver.DefaultsAsync(db, form.PlainFields, person, language, cancellationToken))
            {
                if (value is not null)
                {
                    draft.Answers[key] = JsonSerializer.SerializeToElement(value);
                }
            }
        }

        state.Request = draft;
        state.AddService(service.Service.Id);
        audit.Add(AuditCategory.Change, "channels.virtual-agent.request-started", "chat_session", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["serviceId"] = service.Service.Id.ToString() } });
        await AskNextAsync(conversations, session, state, person, service, form, cancellationToken,
            prefix: T(language, "assistant.request-start").Replace("{service}", name, StringComparison.Ordinal));
        return TurnOutcome.Answered;
    }

    /// <summary>
    /// Takes the person's answer while a request or action is in progress; null when none is (the
    /// model answers). Does not save.
    /// </summary>
    public async Task<TurnOutcome?> ContinueAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, ChatMessage last, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(last);
        if (state.Request is not null)
        {
            return await ContinueRequestAsync(conversations, session, state, person, last.Body.Trim(), cancellationToken);
        }

        if (state.Action is not null)
        {
            return await ContinueActionAsync(conversations, session, state, person, last.Body.Trim(), cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// Task V2: a file the person sent in the web chat while a document or file question is asked:
    /// it becomes their upload for that question. Does not save.
    /// </summary>
    public async Task<bool> TakeFileAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, TicketAttachment file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(file);
        if (state.Request is not { Asking: { } asking, Confirming: false } draft || session.VisitorUserId is not { } personId)
        {
            return false;
        }

        var person = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == personId, cancellationToken);
        var service = person is null ? null : await PublishedServices.FindAsync(db, await CatalogScope.OfUserAsync(db, person, cancellationToken), draft.ServiceId, cancellationToken);
        if (service is null)
        {
            return false;
        }

        if (asking.StartsWith("doc:", StringComparison.Ordinal))
        {
            var key = asking[4..];
            file.FormFieldKey = ServiceCards.UploadFieldOf(key);
            (draft.Documents.TryGetValue(key, out var list) ? list : draft.Documents[key] = []).Add(file.Id);
        }
        else
        {
            file.FormFieldKey = asking;
            draft.Answers[asking] = JsonSerializer.SerializeToElement(new[] { file.Id.ToString() });
        }

        var form = service.Card.FormId is { } formId ? await FormResolver.PublishedAsync(db, formId, cancellationToken) : null;
        await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
        return true;
    }

    private async Task<TurnOutcome> ContinueRequestAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, string text, CancellationToken cancellationToken)
    {
        var draft = state.Request!;
        var language = session.Language;
        if (Is(text, Cancel) || person is null)
        {
            state.Request = null;
            await conversations.SayAsync(session, T(language, "assistant.request-cancelled"), cancellationToken);
            return TurnOutcome.Answered;
        }

        var service = await PublishedServices.FindAsync(db, await CatalogScope.OfUserAsync(db, person, cancellationToken), draft.ServiceId, cancellationToken);
        var form = service?.Card.FormId is { } formId ? await FormResolver.PublishedAsync(db, formId, cancellationToken) : null;
        if (service is null || form?.Version.Id != draft.FormVersionId)
        {
            // The service was withdrawn or its form changed meanwhile: the full form has the current one.
            state.Request = null;
            await conversations.SayAsync(session, T(language, "assistant.request-form")
                .Replace("{service}", service is null ? string.Empty : NameOf(service, language), StringComparison.Ordinal)
                .Replace("{url}", conversations.PageUrl(language, $"/catalog/{draft.ServiceId}/request"), StringComparison.Ordinal), cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Confirming)
        {
            if (Is(text, Yes))
            {
                return await SubmitAsync(conversations, session, state, person, service, cancellationToken);
            }

            if (Is(text, No))
            {
                state.Request = null;
                await conversations.SayAsync(session, T(language, "assistant.request-cancelled"), cancellationToken);
                return TurnOutcome.Answered;
            }

            await conversations.SayAsync(session, T(language, "assistant.yes-no"), cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Asking is null)
        {
            await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Asking == "details")
        {
            draft.Details = IncidentText(text);
            draft.Asking = null;
            await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Asking.StartsWith("doc:", StringComparison.Ordinal))
        {
            var document = service.Card.Documents.FirstOrDefault(d => d.Key == draft.Asking[4..]);
            if (document is { Required: false } && Is(text, Skip))
            {
                draft.Skipped.Add(draft.Asking);
                await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
            }
            else
            {
                await AskAsync(conversations, session, draft, service, form, cancellationToken);
            }

            return TurnOutcome.Answered;
        }

        var field = form?.PlainFields.FirstOrDefault(f => f.Key == draft.Asking);
        if (field is null)
        {
            draft.Asking = null;
            await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
            return TurnOutcome.Answered;
        }

        var required = FormRules.Evaluate(form!.PlainFields, Working(draft))[field.Key].Required;
        if (!required && Is(text, Skip))
        {
            draft.Skipped.Add(field.Key);
            await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
            return TurnOutcome.Answered;
        }

        if (field.Type == FieldType.File)
        {
            await AskAsync(conversations, session, draft, service, form, cancellationToken);
            return TurnOutcome.Answered;
        }

        var value = Parse(field, text, language);
        var errors = value is null ? [] : FormAnswers.Check(form.PlainFields, Working(draft, field.Key, value), []).Errors
            .Where(e => e.Field == field.Key || e.Field.StartsWith(field.Key + ".", StringComparison.Ordinal)).ToList();
        if (value is null || errors.Count > 0)
        {
            await AskAsync(conversations, session, draft, service, form, cancellationToken, T(language, "assistant.request-invalid")
                + (language == LocalizedText.English && errors.FirstOrDefault() is { } error ? $" ({error.Message})" : string.Empty));
            return TurnOutcome.Answered;
        }

        draft.Answers[field.Key] = JsonSerializer.SerializeToElement(value);
        await AskNextAsync(conversations, session, state, person, service, form, cancellationToken);
        return TurnOutcome.Answered;
    }

    // The next question: the first visible field without an answer (rules applied to the answers so far), then the documents, then the summary.
    private static async Task AskNextAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, PublishedService service, ResolvedForm? form,
        CancellationToken cancellationToken, string? prefix = null)
    {
        var draft = state.Request!;
        draft.Asking = null;
        if (form is null)
        {
            draft.Asking = draft.Details is null ? "details" : null;
        }
        else
        {
            var states = FormRules.Evaluate(form.PlainFields, Working(draft));
            foreach (var field in form.PlainFields)
            {
                var fieldState = states[field.Key];
                if (fieldState.Visible && !fieldState.ReadOnly && !draft.Skipped.Contains(field.Key)
                    && (!draft.Answers.TryGetValue(field.Key, out var answer) || answer.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined))
                {
                    if (!Conversational.Contains(field.Type) && !(field.Type == FieldType.File && session.Channel == ConversationChannel.Web))
                    {
                        if (!fieldState.Required)
                        {
                            continue;
                        }

                        // A required field a conversation cannot fill: the full form.
                        state.Request = null;
                        await conversations.SayAsync(session, T(session.Language, "assistant.request-form").Replace("{service}", NameOf(service, session.Language), StringComparison.Ordinal)
                            .Replace("{url}", conversations.PageUrl(session.Language, $"/catalog/{service.Service.Id}/request"), StringComparison.Ordinal), cancellationToken);
                        return;
                    }

                    draft.Asking = field.Key;
                    break;
                }
            }
        }

        if (draft.Asking is null)
        {
            foreach (var document in service.Card.Documents.Where(d => !draft.Documents.ContainsKey(d.Key) && !draft.Skipped.Contains($"doc:{d.Key}")))
            {
                draft.Asking = $"doc:{document.Key}";
                break;
            }
        }

        if (draft.Asking is not null)
        {
            await AskAsync(conversations, session, draft, service, form, cancellationToken, prefix);
            return;
        }

        draft.Confirming = true;
        await conversations.SayAsync(session, Prefixed(prefix) + T(session.Language, "assistant.request-confirm")
            .Replace("{service}", NameOf(service, session.Language), StringComparison.Ordinal)
            .Replace("{answers}", AnswersText(session.Language, draft, service, form), StringComparison.Ordinal), cancellationToken);
    }

    private static async Task AskAsync(
        VirtualAgentConversations conversations, ChatSession session, RequestDraft draft, PublishedService service, ResolvedForm? form, CancellationToken cancellationToken,
        string? prefix = null)
    {
        var language = session.Language;
        if (draft.Asking == "details")
        {
            await conversations.SayAsync(session, Prefixed(prefix) + T(language, "assistant.request-details"), cancellationToken);
            return;
        }

        if (draft.Asking!.StartsWith("doc:", StringComparison.Ordinal))
        {
            var document = service.Card.Documents.First(d => d.Key == draft.Asking[4..]);
            await conversations.SayAsync(session, Prefixed(prefix) + T(language, document.Required ? "assistant.request-document" : "assistant.request-document-optional")
                .Replace("{document}", In(document.Name, language) ?? document.Key, StringComparison.Ordinal), cancellationToken);
            return;
        }

        var field = form!.PlainFields.First(f => f.Key == draft.Asking);
        var required = FormRules.Evaluate(form.PlainFields, Working(draft))[field.Key].Required;
        var question = new StringBuilder(Prefixed(prefix)).Append(In(field.Label, language) ?? field.Key);
        if (field.Help is { } help && In(help, language) is { Length: > 0 } helpText)
        {
            question.Append('\n').Append(helpText);
        }

        switch (field.Type)
        {
            case FieldType.Dropdown or FieldType.Radio:
                question.Append('\n').Append(T(language, field.Multiple ? "assistant.request-choose-many" : "assistant.request-choose"));
                var options = field.Options ?? [];
                for (var i = 0; i < options.Count; i++)
                {
                    question.Append('\n').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". ").Append(In(options[i].Label, language) ?? options[i].Value);
                }

                break;
            case FieldType.Checkbox:
                question.Append(' ').Append(T(language, "assistant.request-yes-no"));
                break;
            case FieldType.Date:
                question.Append(' ').Append(T(language, "assistant.request-date"));
                break;
            case FieldType.Number:
                question.Append(' ').Append(T(language, "assistant.request-number"));
                break;
            case FieldType.File:
                question.Append('\n').Append(T(language, "assistant.request-attach"));
                break;
        }

        if (!required)
        {
            question.Append('\n').Append(T(language, "assistant.request-optional"));
        }

        await conversations.SayAsync(session, question.ToString(), cancellationToken);
    }

    private async Task<TurnOutcome> SubmitAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount person, PublishedService service, CancellationToken cancellationToken)
    {
        var draft = state.Request!;
        var language = session.Language;
        var tracked = await db.Users.SingleAsync(u => u.Id == person.Id, cancellationToken);
        if (user.Account is null)
        {
            // WhatsApp, SMS and Teams answers are made in the background: the request is the person's own, with their roles.
            var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).Where(r => db.UserRoles.Any(ur => ur.UserId == person.Id && ur.RoleId == r.Id))
                .ToListAsync(cancellationToken);
            user.Set(tracked, roles, hasMfa: false);
        }

        var answers = new JsonObject();
        foreach (var (key, value) in draft.Answers)
        {
            answers[key] = JsonNode.Parse(value.GetRawText());
        }

        var creator = services.GetRequiredService<ServiceRequestCreator>();
        var (prepared, problem) = await creator.PrepareAsync(new NewServiceRequest
        {
            Service = service,
            Requester = tracked,
            CreatedById = person.Id,
            Channel = ChannelOf(session.Channel),
            Description = draft.Details,
            FormVersionId = draft.FormVersionId,
            Answers = draft.FormVersionId is null ? null : answers,
            Documents = draft.Documents.Count == 0 ? null : draft.Documents.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal),
            UploaderId = person.Id,
        }, cancellationToken);
        if (problem is not null)
        {
            state.Request = null;
            var reason = problem is Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult p ? p.ProblemDetails.Title ?? "refused" : "refused";
            audit.Add(AuditCategory.Change, "channels.virtual-agent.request-refused", "chat_session", session.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["serviceId"] = service.Service.Id.ToString(), ["reason"] = reason } });
            await conversations.SayAsync(session, T(language, "assistant.request-refused")
                .Replace("{url}", conversations.PageUrl(language, $"/catalog/{service.Service.Id}/request"), StringComparison.Ordinal), cancellationToken);
            return TurnOutcome.Answered;
        }

        var owned = db.Database.CurrentTransaction is null;
        await using var transaction = owned ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var ticket = await creator.SaveAsync(prepared!, cancellationToken);
        session.TicketId ??= ticket.Id;
        state.Request = null;
        audit.Add(AuditCategory.Change, "channels.virtual-agent.request-raised", "ticket", ticket.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["chatSessionId"] = session.Id.ToString(), ["channel"] = session.Channel.ToString() } });
        await conversations.SayAsync(session, T(language, "assistant.request-sent").Replace("{number}", ticket.Number, StringComparison.Ordinal), cancellationToken);
        session.Collected = state.Write();
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return TurnOutcome.Answered;
    }

    // Whether a conversation can fill the service's form: every required field it cannot ask sends the full form's link instead.
    private static bool Fits(ChatSession session, ServiceCard card, ResolvedForm? form)
    {
        if (session.Channel != ConversationChannel.Web && card.Documents.Any(d => d.Required))
        {
            return false;
        }

        return form is null || form.PlainFields.All(f => !f.Required || Conversational.Contains(f.Type) || (f.Type == FieldType.File && session.Channel == ConversationChannel.Web)
            || f.ProfileDefault is not null || f.DefaultValue is not null);
    }

    private static JsonObject Working(RequestDraft draft, string? key = null, JsonNode? value = null)
    {
        var working = new JsonObject();
        foreach (var (name, answer) in draft.Answers)
        {
            working[name] = JsonNode.Parse(answer.GetRawText());
        }

        if (key is not null)
        {
            working[key] = value?.DeepClone();
        }

        return working;
    }

    // An answer as the form engine takes it: text, a number, an ISO date, yes or no, or an option's value (by its number or label).
    internal static JsonNode? Parse(FormField field, string text, string language)
    {
        ArgumentNullException.ThrowIfNull(field);
        var plain = Western(text.Trim());
        switch (field.Type)
        {
            case FieldType.Number:
                return decimal.TryParse(plain.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : null;
            case FieldType.Date:
                string[] formats = ["yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "d.M.yyyy"];
                return DateOnly.TryParseExact(plain, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : null;
            case FieldType.Checkbox:
                return Is(text, Yes) ? JsonValue.Create(true) : Is(text, No) ? JsonValue.Create(false) : null;
            case FieldType.Dropdown or FieldType.Radio:
            {
                var options = field.Options ?? [];
                var picked = new List<string>();
                foreach (var part in field.Multiple ? plain.Split([',', '،', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [plain])
                {
                    var option = int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= options.Count ? options[n - 1]
                        : options.FirstOrDefault(o => Same(o.Value, part) || Same(o.Label.En, part) || Same(o.Label.Ar, part));
                    if (option is null)
                    {
                        return null;
                    }

                    picked.Add(option.Value);
                }

                return field.Multiple ? new JsonArray([.. picked.Distinct().Select(v => (JsonNode)JsonValue.Create(v)!)]) : picked.Count == 1 ? JsonValue.Create(picked[0]) : null;
            }

            default:
                return text.Length == 0 ? null : JsonValue.Create(text);
        }
    }

    private static string AnswersText(string language, RequestDraft draft, PublishedService service, ResolvedForm? form)
    {
        var lines = new List<string>();
        if (draft.Details is { } details)
        {
            lines.Add(details);
        }

        foreach (var field in form?.PlainFields ?? [])
        {
            if (draft.Answers.TryGetValue(field.Key, out var answer) && answer.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                lines.Add($"• {In(field.Label, language) ?? field.Key}: {Display(field, answer, language)}");
            }
        }

        foreach (var document in service.Card.Documents.Where(d => draft.Documents.ContainsKey(d.Key)))
        {
            lines.Add($"• {In(document.Name, language) ?? document.Key}: {draft.Documents[document.Key].Count.ToString(CultureInfo.InvariantCulture)} {(language == LocalizedText.Arabic ? "ملف" : "file(s)")}");
        }

        return string.Join('\n', lines);
    }

    private static string Display(FormField field, JsonElement answer, string language)
    {
        string Option(string value) => field.Options?.FirstOrDefault(o => o.Value == value) is { } option ? In(option.Label, language) ?? value : value;
        return field.Type switch
        {
            FieldType.Checkbox => answer.ValueKind == JsonValueKind.True ? (language == LocalizedText.Arabic ? "نعم" : "yes") : (language == LocalizedText.Arabic ? "لا" : "no"),
            FieldType.Dropdown or FieldType.Radio when answer.ValueKind == JsonValueKind.Array => string.Join(", ", answer.EnumerateArray().Select(v => Option(v.GetString() ?? string.Empty))),
            FieldType.Dropdown or FieldType.Radio => Option(answer.GetString() ?? string.Empty),
            FieldType.File => language == LocalizedText.Arabic ? "ملف مرفق" : "file attached",
            _ => answer.ValueKind == JsonValueKind.String ? answer.GetString()! : answer.GetRawText(),
        };
    }

    // --- Approved actions ---

    /// <summary>The active actions the person may ask for here, by reference (<c>a1</c>, <c>a2</c>, …).</summary>
    public async Task<List<OfferedAction>> OfferedActionsAsync(ChatSession session, UserAccount? person, string language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var actions = await db.VirtualAgentActions.AsNoTracking().Where(a => a.Active).OrderBy(a => a.Key).ToListAsync(cancellationToken);
        if (actions.Count == 0)
        {
            return [];
        }

        var roles = person is null ? [] : (await db.UserRoles.AsNoTracking().Where(r => r.UserId == person.Id).Select(r => r.Role!.Key).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var groups = person is null ? [] : await CustomerGroupsAsync(person, cancellationToken);
        var offered = new List<OfferedAction>();
        foreach (var action in actions.Where(a => MayAsk(a, person, roles, groups)))
        {
            offered.Add(new OfferedAction(action, new GroundingAction($"a{offered.Count + 1}", In(action.Name, language) ?? action.Key, In(action.Description, language) ?? string.Empty)));
        }

        return offered;
    }

    /// <summary>Who may ask for an action: known people when it says so, holders of its roles, members of its customer groups (any, when it names none).</summary>
    public static bool MayAsk(VirtualAgentAction action, UserAccount? person, IReadOnlySet<string> roles, IReadOnlyCollection<Guid> customerGroups)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(customerGroups);
        if (person is null)
        {
            return !action.SignedInOnly && action.RoleKeys.Length == 0 && action.CustomerGroupIds.Length == 0;
        }

        var byRole = action.RoleKeys.Length == 0 || action.RoleKeys.Any(roles.Contains);
        var byGroup = action.CustomerGroupIds.Length == 0 || action.CustomerGroupIds.Any(customerGroups.Contains);
        return action.RoleKeys.Length > 0 && action.CustomerGroupIds.Length > 0 ? byRole || byGroup : byRole && byGroup;
    }

    /// <summary>Starts <paramref name="action"/>: its first input, the code, or the confirmation. Does not save.</summary>
    public async Task<TurnOutcome> StartActionAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, VirtualAgentAction action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        state.Action = new ActionDraft { ActionId = action.Id, Verified = !NeedsCode(session, action) };
        audit.Add(AuditCategory.Change, "channels.virtual-agent.action-started", "chat_session", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = action.Key } });
        await NextActionStepAsync(conversations, session, state, person, action, cancellationToken);
        return TurnOutcome.Answered;
    }

    private static bool NeedsCode(ChatSession session, VirtualAgentAction action) => action.Sensitive && session.Channel != ConversationChannel.Web;

    private async Task<TurnOutcome> ContinueActionAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, string text, CancellationToken cancellationToken)
    {
        var draft = state.Action!;
        var language = session.Language;
        var action = await db.VirtualAgentActions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == draft.ActionId && a.Active, cancellationToken);
        if (action is null || Is(text, Cancel))
        {
            state.Action = null;
            await conversations.SayAsync(session, T(language, "assistant.action-cancelled"), cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Asking is { } asking)
        {
            var input = VirtualAgentActions.InputsOf(action).FirstOrDefault(i => i.Key == asking);
            if (input is not null && (text.Length == 0 || text.Length > input.MaxLength) && !(Is(text, Skip) && !input.Required))
            {
                await conversations.SayAsync(session, T(language, "assistant.request-invalid") + "\n" + (In(input.Label, language) ?? input.Key), cancellationToken);
                return TurnOutcome.Answered;
            }

            if (input is not null && !Is(text, Skip))
            {
                draft.Inputs[asking] = text;
            }

            draft.Asking = null;
            if (input is not null && Is(text, Skip))
            {
                draft.Inputs[asking] = string.Empty;
            }

            await NextActionStepAsync(conversations, session, state, person, action, cancellationToken);
            return TurnOutcome.Answered;
        }

        if (!draft.Verified && draft.CodeHash is { } hash)
        {
            var now = time.GetUtcNow();
            if (draft.CodeExpiresAt < now || draft.CodeAttempts >= MaxCodeAttempts)
            {
                state.Action = null;
                await conversations.SayAsync(session, T(language, "assistant.action-code-expired"), cancellationToken);
                return TurnOutcome.Answered;
            }

            var given = Western(text).Replace(" ", string.Empty, StringComparison.Ordinal);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(given)), Encoding.ASCII.GetBytes(hash)))
            {
                draft.CodeAttempts++;
                audit.Add(AuditCategory.Security, "channels.virtual-agent.code-wrong", "chat_session", session.Id.ToString());
                await conversations.SayAsync(session, T(language, draft.CodeAttempts >= MaxCodeAttempts ? "assistant.action-code-expired" : "assistant.action-code-wrong"), cancellationToken);
                if (draft.CodeAttempts >= MaxCodeAttempts)
                {
                    state.Action = null;
                }

                return TurnOutcome.Answered;
            }

            draft.Verified = true;
            draft.CodeHash = null;
            draft.LinkHash = null;
            audit.Add(AuditCategory.Security, "channels.virtual-agent.identity-proven", "chat_session", session.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["by"] = "code" } });
            await NextActionStepAsync(conversations, session, state, person, action, cancellationToken);
            return TurnOutcome.Answered;
        }

        if (draft.Confirming)
        {
            if (Is(text, Yes))
            {
                return await RunActionAsync(conversations, session, state, person, action, cancellationToken);
            }

            if (Is(text, No))
            {
                state.Action = null;
                await conversations.SayAsync(session, T(language, "assistant.action-cancelled"), cancellationToken);
                return TurnOutcome.Answered;
            }

            await conversations.SayAsync(session, T(language, "assistant.yes-no"), cancellationToken);
            return TurnOutcome.Answered;
        }

        await NextActionStepAsync(conversations, session, state, person, action, cancellationToken);
        return TurnOutcome.Answered;
    }

    // Inputs first, then proof of identity, then the person's yes (or straight on when the action needs none).
    private async Task NextActionStepAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, VirtualAgentAction action, CancellationToken cancellationToken)
    {
        var draft = state.Action!;
        var language = session.Language;
        if (VirtualAgentActions.InputsOf(action).FirstOrDefault(i => !draft.Inputs.ContainsKey(i.Key)) is { } input)
        {
            draft.Asking = input.Key;
            await conversations.SayAsync(session, (In(input.Label, language) ?? input.Key) + (input.Required ? string.Empty : "\n" + T(language, "assistant.request-optional")), cancellationToken);
            return;
        }

        if (!draft.Verified)
        {
            if (draft.CodeHash is null && !await SendCodeAsync(conversations, session, state, person, action, cancellationToken))
            {
                return;
            }

            await conversations.SayAsync(session, T(language, "assistant.action-code-sent") + "\n" + T(language, "assistant.action-link")
                .Replace("{url}", conversations.PageUrl(language, "/assistant/verify#" + NewLink(session, draft)), StringComparison.Ordinal), cancellationToken);
            return;
        }

        if (action.Approval == VirtualAgentApproval.None)
        {
            await RunActionAsync(conversations, session, state, person, action, cancellationToken);
            return;
        }

        draft.Confirming = true;
        await conversations.SayAsync(session, T(language, "assistant.action-confirm")
            .Replace("{action}", In(action.Name, language) ?? action.Key, StringComparison.Ordinal)
            .Replace("{details}", InputsText(language, action, draft), StringComparison.Ordinal), cancellationToken);
    }

    // Task M4: a new one-time sign-in link for the action's proof: "<chat id>.<secret>", only the secret's hash kept.
    private static string NewLink(ChatSession session, ActionDraft draft)
    {
        var secret = Base64Url(RandomNumberGenerator.GetBytes(32));
        draft.LinkHash = Hash(secret);
        return $"{session.Id:N}.{secret}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Task M4 (Phase 4 plan decision 22): the person opened the conversation's one-time sign-in link
    /// and signed in. When the signed-in account is the conversation's person and the link is the
    /// current one and not expired, their identity is proven and the action goes on in the
    /// conversation. The chat row is locked so the background answers never overwrite the proof.
    /// Returns whether the link was accepted; every outcome is audited.
    /// </summary>
    public async Task<LinkProof> ProveByLinkAsync(VirtualAgentConversations conversations, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        var parts = (token ?? string.Empty).Split('.', 2);
        if (user.Account is not { } person || parts.Length != 2 || !Guid.TryParseExact(parts[0], "N", out var sessionId) || parts[1].Length is < 20 or > 100)
        {
            return LinkProof.NotValid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Lock the row first, then read it through the model (row-level security applies to both).
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM chat_sessions WHERE id = {sessionId} FOR UPDATE", cancellationToken);
        var session = await db.ChatSessions.SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        var state = ConversationState.Read(session?.Collected);
        var draft = state.Action;
        if (session is null || session.State == ChatState.Ended || draft is null || draft.Verified || draft.LinkHash is not { } hash
            || draft.CodeExpiresAt < time.GetUtcNow()
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(parts[1])), Encoding.ASCII.GetBytes(hash)))
        {
            audit.Add(AuditCategory.Security, "channels.virtual-agent.link-refused", "chat_session", session?.Id.ToString() ?? sessionId.ToString());
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return LinkProof.NotValid;
        }

        if (session.VisitorUserId != person.Id)
        {
            // Someone else signed in: the link is used up so it cannot be tried again.
            draft.LinkHash = null;
            session.Collected = state.Write();
            audit.Add(AuditCategory.Security, "channels.virtual-agent.link-other-person", "chat_session", session.Id.ToString());
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return LinkProof.OtherPerson;
        }

        draft.Verified = true;
        draft.CodeHash = null;
        draft.LinkHash = null;
        audit.Add(AuditCategory.Security, "channels.virtual-agent.identity-proven", "chat_session", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["by"] = "link" } });
        var action = await db.VirtualAgentActions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == draft.ActionId && a.Active, cancellationToken);
        var account = await db.Users.AsNoTracking().SingleAsync(u => u.Id == person.Id, cancellationToken);
        if (action is null)
        {
            state.Action = null;
            await conversations.SayAsync(session, T(session.Language, "assistant.action-cancelled"), cancellationToken);
        }
        else
        {
            await conversations.SayAsync(session, T(session.Language, "assistant.action-link-proven"), cancellationToken);
            await NextActionStepAsync(conversations, session, state, account, action, cancellationToken);
        }

        session.Collected = state.Write();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return LinkProof.Proven;
    }

    // A one-time code to the person's own email, by B5's email delivery; never by the channel being proven.
    private async Task<bool> SendCodeAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, VirtualAgentAction action, CancellationToken cancellationToken)
    {
        var language = session.Language;
        if (person?.Email is not { Length: > 0 } email)
        {
            state.Action = null;
            await conversations.SayAsync(session, T(language, "assistant.action-sign-in").Replace("{url}", conversations.PageUrl(language, "/my-tickets"), StringComparison.Ordinal), cancellationToken);
            return false;
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var draft = state.Action!;
        draft.CodeHash = Hash(code);
        draft.CodeExpiresAt = time.GetUtcNow() + CodeLifetime;
        draft.CodeAttempts = 0;
        var account = await db.Users.AsNoTracking().SingleAsync(u => u.Id == person.Id, cancellationToken);
        var format = await composer.FormatAsync(account, cancellationToken);
        var template = NotificationTexts.For(format.Language).Templates[NotificationEvents.AssistantCode];
        var rendered = await composer.RenderAsync(template, new Dictionary<string, PlaceholderValue>(StringComparer.Ordinal)
        {
            [Placeholders.AssistantCode] = PlaceholderValue.OfText(code),
            [Placeholders.AssistantAction] = PlaceholderValue.OfText(In(action.Name, format.Language) ?? action.Key),
        }, account, format, "/my-tickets", cancellationToken);
        db.NotificationDeliveries.Add(new NotificationDelivery
        {
            RecipientId = account.Id,
            EventType = NotificationEvents.AssistantCode,
            Address = email,
            Language = format.Language,
            Subject = rendered.Subject,
            HtmlBody = rendered.Html,
            TextBody = rendered.Text,
        });
        audit.Add(AuditCategory.Security, "channels.virtual-agent.code-sent", "chat_session", session.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = action.Key } });
        return true;
    }

    private async Task<TurnOutcome> RunActionAsync(
        VirtualAgentConversations conversations, ChatSession session, ConversationState state, UserAccount? person, VirtualAgentAction action, CancellationToken cancellationToken)
    {
        var draft = state.Action!;
        var language = session.Language;
        state.Action = null;
        var inputs = draft.Inputs.Where(i => i.Value.Length > 0).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal);
        var name = In(action.Name, language) ?? action.Key;
        var summary = $"{In(action.Name, LocalizedText.English) ?? action.Key} for {person?.DisplayName ?? session.VisitorName}{InputsText(LocalizedText.English, action, draft)}";
        // The conversation is saved first: the action's record refers to it.
        session.Collected = state.Write();
        await db.SaveChangesAsync(cancellationToken);
        var (record, result) = await services.GetRequiredService<VirtualAgentActions>().RequestAsync(action, session, person, inputs, summary, cancellationToken);
        if (result is null)
        {
            await conversations.SayAsync(session, T(language, "assistant.action-pending").Replace("{action}", name, StringComparison.Ordinal), cancellationToken);
            return TurnOutcome.Answered;
        }

        await conversations.SayAsync(session, ResultText(language, name, result), cancellationToken);
        return TurnOutcome.Answered;
    }

    /// <summary>What the person is told when an action ended.</summary>
    public static string ResultText(string language, string name, ActionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var text = T(language, result.Succeeded ? "assistant.action-done" : "assistant.action-failed").Replace("{action}", name, StringComparison.Ordinal);
        return result.Succeeded && result.Details is { Length: > 0 } details ? $"{text}\n{details}" : text;
    }

    private static string InputsText(string language, VirtualAgentAction action, ActionDraft draft)
    {
        var inputs = VirtualAgentActions.InputsOf(action);
        var given = inputs.Where(i => draft.Inputs.GetValueOrDefault(i.Key) is { Length: > 0 }).Select(i => $"{In(i.Label, language) ?? i.Key} {draft.Inputs[i.Key]}").ToList();
        return given.Count == 0 ? string.Empty : $" ({string.Join(language == LocalizedText.Arabic ? "، " : ", ", given)})";
    }

    /// <summary>The draft request's lines for the handover summary.</summary>
    public string? DraftSummary(ChatSession session, ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(state);
        if (state.Request is not { } draft)
        {
            return null;
        }

        var ar = session.Language == LocalizedText.Arabic;
        var service = db.CatalogServices.AsNoTracking().Where(s => s.Id == draft.ServiceId).Select(s => new { s.Code, s.Name }).FirstOrDefault();
        var lines = new List<string> { (ar ? "طلب قيد التعبئة: " : "Request being filled in: ") + (service is null ? draft.ServiceId.ToString() : $"{service.Code} {service.Name.Get(session.Language) ?? service.Name.En}") };
        if (draft.Details is { } details)
        {
            lines.Add(details);
        }

        foreach (var (key, value) in draft.Answers)
        {
            lines.Add($"• {key}: {(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText())}");
        }

        return string.Join('\n', lines);
    }

    private async Task<IReadOnlyCollection<Guid>> CustomerGroupsAsync(UserAccount person, CancellationToken cancellationToken)
    {
        var groups = await db.CustomerGroups.AsNoTracking().Where(g => g.Active).Include(g => g.Members.Where(m => m.UserId == person.Id)).ToListAsync(cancellationToken);
        return [.. groups.Where(g => g.Members.Count > 0 || Zelvo.Tickets.Sla.SlaMatcher.InDomain(g, person.Email)).Select(g => g.Id)];
    }

    private static TicketChannel ChannelOf(ConversationChannel channel) => channel switch
    {
        ConversationChannel.WhatsApp => TicketChannel.WhatsApp,
        ConversationChannel.Sms => TicketChannel.Sms,
        ConversationChannel.Teams => TicketChannel.Teams,
        _ => TicketChannel.Chat,
    };

    private static string NameOf(PublishedService service, string language) =>
        In(service.Card.Name, language) ?? In(service.Service.Name, language) ?? service.Service.Code;

    private static string IncidentText(string text) => text.Length <= Ticket.DescriptionMaxLength ? text : text[..Ticket.DescriptionMaxLength];

    private static string? In(LocalizedText text, string language) => text.Get(language) ?? text.En ?? text.Ar;

    private static string T(string language, string key) => VirtualAgentConversations.Term(language, key);

    private static string Prefixed(string? prefix) => prefix is { Length: > 0 } ? prefix + "\n\n" : string.Empty;

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    // Arabic-Indic digits as Western ones.
    private static string Western(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠')) : c is >= '۰' and <= '۹' ? (char)('0' + (c - '۰')) : c);
        }

        return builder.ToString();
    }

    private static bool Is(string text, string[] words)
    {
        var plain = text.Trim().TrimEnd('.', '!', '؟', '?', '،', ',').Trim().ToLowerInvariant();
        return words.Contains(plain, StringComparer.Ordinal);
    }

    private static bool Same(string? a, string b) => a is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Task M4: how a one-time sign-in link of the virtual agent ended.</summary>
internal enum LinkProof
{
    /// <summary>The person's identity was proven.</summary>
    Proven,

    /// <summary>The link does not exist, was used or expired.</summary>
    NotValid,

    /// <summary>Someone other than the conversation's person signed in; the link is used up.</summary>
    OtherPerson,
}
