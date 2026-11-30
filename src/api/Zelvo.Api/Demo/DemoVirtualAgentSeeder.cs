using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Catalog;
using Zelvo.Api.Conversations;
using Zelvo.Data;
using Zelvo.Data.Channels;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task V1 (module 23): the virtual agent answers first on the portal's chat widget and on the
/// WhatsApp number (which stays turned off: demo installations reach no real provider), with two
/// sample conversations in the organisation's language: on WhatsApp the sample requester asks
/// where their incident stands and is answered with its status and team, and on the portal they
/// ask a service's FAQ question, then ask for a person: that chat waits in the group's queue with
/// the summary of what the virtual agent collected, for the sample agent to accept.
/// </summary>
internal sealed class DemoVirtualAgentSeeder : IDemoSeeder
{
    public string Key => "v1-virtual-agent";

    public int Order => 335;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        if (await db.ChatSessions.AnyAsync(c => c.Channel != ConversationChannel.Web || c.State == ChatState.Waiting, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var organisation = context.Organisation;
        var language = organisation.DefaultLanguage;
        var arabic = language == LocalizedText.Arabic;
        var requesterUser = organisation.User("requester")!;
        var requester = await db.Users.SingleAsync(u => u.Email == organisation.UsernameOf(requesterUser), cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;

        // 1. WhatsApp: a status check of the requester's own incident (with the team, never the agent).
        var whatsApp = await db.MessagingChannels.FirstOrDefaultAsync(c => c.Kind == MessagingKind.WhatsApp, cancellationToken).ConfigureAwait(false);
        var contact = whatsApp is null ? null : await db.MessagingContacts.FirstOrDefaultAsync(c => c.ChannelId == whatsApp.Id && c.UserId == requester.Id, cancellationToken).ConfigureAwait(false);
        var incident = await db.Tickets.AsNoTracking().Where(t => t.RequesterId == requester.Id && t.Type == TicketType.Incident && t.Channel != TicketChannel.WhatsApp
                && t.State != TicketState.Closed && t.GroupId != null)
            .OrderByDescending(t => t.UpdatedAt).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (whatsApp is not null && contact is not null && incident is not null)
        {
            whatsApp.VirtualAgent = true;
            var team = await db.SupportGroups.AsNoTracking().Where(g => g.Id == incident.GroupId).Select(g => g.Name).SingleAsync(cancellationToken).ConfigureAwait(false);
            var teamName = team.Get(language) ?? team.En ?? team.Ar ?? string.Empty;
            var start = now.AddHours(-26);
            var session = new ChatSession
            {
                Channel = ConversationChannel.WhatsApp, MessagingChannelId = whatsApp.Id, MessagingContactId = contact.Id, GroupId = whatsApp.GroupId,
                VisitorUserId = requester.Id, VisitorName = requester.DisplayName ?? requesterUser.DisplayName, VisitorEmail = requester.Email ?? string.Empty,
                Language = language, State = ChatState.Ended, EndedBy = ChatEndedBy.System, StartedAt = start, EndedAt = start.AddMinutes(32),
                LastVisitorActivityAt = start.AddMinutes(2),
                Collected = new ConversationState { Tickets = [incident.Number] }.Write(),
            };
            db.ChatSessions.Add(session);
            db.ChatMessages.Add(new ChatMessage
            {
                SessionId = session.Id, Sender = ChatSender.Visitor, CreatedAt = start,
                Body = arabic ? $"وين وصل طلبي {incident.Number}؟" : $"Hi, where is my ticket {incident.Number}?",
            });
            var answer = arabic
                ? $"طلبكم {incident.Number} «{incident.Title}» قيد المعالجة لدى فريق {teamName}، وسيتم إبلاغكم بأي تحديث هنا."
                : $"Your ticket {incident.Number} \"{incident.Title}\" is being handled by the {teamName} team. You will be told here about any update.";
            db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.Assistant, Body = answer, CreatedAt = start.AddSeconds(4) });
            db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.System, Body = string.Empty, Event = Zelvo.Channels.ChatEvents.Ended, CreatedAt = start.AddMinutes(32) });
            db.ChannelMessages.Add(new ChannelMessage
            {
                ChannelId = whatsApp.Id, ContactId = contact.Id, Direction = MessageDirection.In, Kind = ChannelMessageKind.Text, ProviderMessageId = "wamid.demo.va.1",
                Text = arabic ? $"وين وصل طلبي {incident.Number}؟" : $"Hi, where is my ticket {incident.Number}?", Status = ChannelMessageStatus.Received, Reason = "virtual-agent",
                CreatedAt = start,
            });
            db.ChannelMessages.Add(new ChannelMessage
            {
                ChannelId = whatsApp.Id, ContactId = contact.Id, Direction = MessageDirection.Out, Kind = ChannelMessageKind.Text, Address = contact.Address,
                Text = answer, Language = language, Status = ChannelMessageStatus.Read, ProviderMessageId = "wamid.demo.va.2", Attempts = 1,
                CreatedAt = start.AddSeconds(4), SentAt = start.AddSeconds(5),
            });
        }

        // 2. The portal: a service FAQ answered with the service cited, then a handover to the queue with the summary.
        var widget = await db.ChatWidgets.FirstOrDefaultAsync(w => w.OnPortal && w.Active, cancellationToken).ConfigureAwait(false);
        var scope = await CatalogScope.OfUserAsync(db, requester, cancellationToken).ConfigureAwait(false);
        var service = (await PublishedServices.VisibleAsync(db, scope, cancellationToken).ConfigureAwait(false))
            .Where(s => s.Card.Faq.Count > 0).OrderBy(s => s.Service.Code, StringComparer.Ordinal).FirstOrDefault();
        if (widget is not null && service is not null)
        {
            widget.VirtualAgent = true;
            var faq = service.Card.Faq[0];
            var serviceName = service.Card.Name.Get(language) ?? service.Card.Name.En ?? service.Service.Code;
            var start = now.AddMinutes(-6);
            // The virtual agent writes its one-line summary in English (task V1); the summary message is in the chat's language.
            var state = new ConversationState { Summary = "Wants to know whether the request can be faster, and asked to speak to someone." };
            state.AddService(service.Service.Id);
            var session = new ChatSession
            {
                WidgetId = widget.Id, GroupId = widget.GroupId, VisitorUserId = requester.Id, VisitorName = requester.DisplayName ?? requesterUser.DisplayName,
                VisitorEmail = requester.Email ?? string.Empty, Language = language, State = ChatState.Waiting, StartedAt = start, LastVisitorActivityAt = start.AddMinutes(2),
                Collected = state.Write(),
            };
            db.ChatSessions.Add(session);
            var lines = new List<ChatMessage>
            {
                new() { SessionId = session.Id, Sender = ChatSender.Visitor, Body = faq.Question.Get(language) ?? faq.Question.En ?? faq.Question.Ar ?? serviceName, CreatedAt = start },
                new()
                {
                    SessionId = session.Id, Sender = ChatSender.Assistant, Body = faq.Answer.Get(language) ?? faq.Answer.En ?? faq.Answer.Ar ?? string.Empty,
                    ServiceCitations = [service.Service.Id], CreatedAt = start.AddSeconds(3),
                },
                new() { SessionId = session.Id, Sender = ChatSender.Visitor, Body = arabic ? "هل يمكن تسريعه؟ أريد التحدث مع أحد الموظفين." : "Can it be faster? I'd like to talk to someone.", CreatedAt = start.AddMinutes(1) },
                new()
                {
                    SessionId = session.Id, Sender = ChatSender.Assistant, CreatedAt = start.AddMinutes(1).AddSeconds(3),
                    Body = arabic ? "سأحوّل المحادثة إلى أحد الموظفين." : "I will pass you to a member of staff.",
                },
                new()
                {
                    SessionId = session.Id, Sender = ChatSender.System, Event = Zelvo.Channels.ChatEvents.Summary, CreatedAt = start.AddMinutes(1).AddSeconds(4),
                    Body = arabic
                        ? $"ملخص المساعد الافتراضي: يرغب في معرفة إمكانية تسريع الطلب، وطلب التحدث مع أحد الموظفين.\nالخدمات: {service.Service.Code} {serviceName}"
                        : $"Virtual agent's summary: {state.Summary}\nServices: {service.Service.Code} {serviceName}",
                },
                new() { SessionId = session.Id, Sender = ChatSender.System, Body = string.Empty, Event = Zelvo.Channels.ChatEvents.Handover, CreatedAt = start.AddMinutes(1).AddSeconds(4) },
            };
            db.ChatMessages.AddRange(lines);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
