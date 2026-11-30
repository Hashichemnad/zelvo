using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conversations;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Channels;
using Zelvo.Data.Connectors;
using Zelvo.Data.Localization;
using Zelvo.Data.Mcp;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task V2 (module 23): the approved action "reset your password" through a REST connector to the
/// demo directory mock (Compose's <c>directory.demo.zelvo.test</c>; it sends no email and keeps
/// nothing), sensitive (a code to the person's email on WhatsApp, SMS and Teams) and confirmed by the
/// person; and the sample requester's laptop request made by conversation in the portal chat, each
/// question asked by Zelvo, answered and confirmed, ending with the request's number.
/// </summary>
internal sealed class DemoVirtualAgentActionsSeeder : IDemoSeeder
{
    public string Key => "v2-virtual-agent-actions";

    public int Order => 336;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        if (await db.VirtualAgentActions.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var organisation = context.Organisation;
        var language = organisation.DefaultLanguage;
        var arabic = language == LocalizedText.Arabic;

        // 1. The password reset through the staff directory (the demo directory mock).
        var directory = new Connector
        {
            Name = arabic ? "دليل الموظفين (تجريبي)" : "Staff directory (demo)",
            Kind = ConnectorKind.Rest,
            Active = true,
            Settings = new ConnectorSettings
            {
                Rest = new RestSettings
                {
                    BaseUrl = "http://directory.demo.zelvo.test:8099",
                    Auth = RestAuth.None,
                    Operations =
                    [
                        new RestOperation
                        {
                            Key = "password-reset",
                            Name = new LocalizedText("Reset password", "إعادة تعيين كلمة المرور"),
                            Method = "POST",
                            Path = "/employees/{{requester.employeeId}}/password-reset",
                            Body = """{"email":"{{requester.email}}"}""",
                            Results = [new RestResultField("sentTo", new LocalizedText("Reset link sent to", "أُرسل رابط إعادة التعيين إلى"), "sentTo")],
                        },
                    ],
                },
            }.Write(),
        };
        db.Connectors.Add(directory);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.VirtualAgentActions.Add(new VirtualAgentAction
        {
            Key = "password_reset",
            Name = new LocalizedText("reset your password", "إعادة تعيين كلمة المرور"),
            Description = new LocalizedText(
                "Sends a link to reset the person's network password to their work email, through the staff directory.",
                "يرسل رابطًا لإعادة تعيين كلمة مرور الشبكة إلى البريد الإلكتروني للعمل، عبر دليل الموظفين."),
            Kind = VirtualAgentActionKind.Connector,
            ConnectorId = directory.Id,
            Operation = "password-reset",
            SignedInOnly = true,
            Sensitive = true,
            Approval = VirtualAgentApproval.PersonConfirms,
        });

        // 2. The requester's laptop request, made by conversation in the portal chat.
        var requesterUser = organisation.User("requester")!;
        var requester = await db.Users.SingleAsync(u => u.Email == organisation.UsernameOf(requesterUser), cancellationToken).ConfigureAwait(false);
        var laptop = await db.CatalogServices.AsNoTracking().FirstOrDefaultAsync(s => s.Code == "IT-LAPTOP", cancellationToken).ConfigureAwait(false);
        var request = laptop is null ? null : await db.Tickets.FirstOrDefaultAsync(t => t.RequesterId == requester.Id && t.Type == TicketType.ServiceRequest
            && db.ServiceRequests.Any(r => r.TicketId == t.Id && r.ServiceId == laptop.Id), cancellationToken).ConfigureAwait(false);
        var widget = await db.ChatWidgets.AsNoTracking().FirstOrDefaultAsync(w => w.OnPortal && w.Active, cancellationToken).ConfigureAwait(false);
        if (laptop is not null && request is not null && widget is not null)
        {
            var start = request.CreatedAt.AddMinutes(-4);
            var state = new ConversationState();
            state.AddService(laptop.Id);
            var session = new ChatSession
            {
                WidgetId = widget.Id, GroupId = widget.GroupId, VisitorUserId = requester.Id, VisitorName = requester.DisplayName ?? requesterUser.DisplayName,
                VisitorEmail = requester.Email ?? string.Empty, Language = language, State = ChatState.Ended, EndedBy = ChatEndedBy.Visitor, TicketId = request.Id,
                StartedAt = start, EndedAt = request.CreatedAt.AddMinutes(1), LastVisitorActivityAt = request.CreatedAt, Collected = state.Write(),
            };
            db.ChatSessions.Add(session);
            var lines = arabic
                ? new (ChatSender Sender, string Text)[]
                {
                    (ChatSender.Visitor, "أحتاج إلى حاسوب محمول جديد"),
                    (ChatSender.Assistant, "سأطرح عليكم أسئلة نموذج حاسوب محمول جديد سؤالًا تلو الآخر. ويمكنكم الرد بكلمة «إلغاء» في أي وقت للتوقف.\n\nالطراز\nيُرجى الرد برقم اختياركم:\n1. قياسي 14 بوصة\n2. عالي الأداء 16 بوصة"),
                    (ChatSender.Visitor, "1"),
                    (ChatSender.Assistant, "ما سبب الطلب؟"),
                    (ChatSender.Visitor, "حاسوبي الحالي عمره خمس سنوات."),
                    (ChatSender.Assistant, "هذا طلبكم لحاسوب محمول جديد:\n• الطراز: قياسي 14 بوصة\n• ما سبب الطلب؟: حاسوبي الحالي عمره خمس سنوات.\n\nيُرجى الرد بكلمة «نعم» لإرساله أو «لا» لإلغائه."),
                    (ChatSender.Visitor, "نعم"),
                    (ChatSender.Assistant, $"تم إرسال طلبكم {request.Number}. ويمكنكم متابعته هنا أو في البوابة ضمن «طلباتي»."),
                }
                : new (ChatSender Sender, string Text)[]
                {
                    (ChatSender.Visitor, "I need a new laptop"),
                    (ChatSender.Assistant, "I will ask you the questions of the form for New laptop, one at a time. Reply \"cancel\" at any time to stop.\n\nModel\nReply with the number of your choice:\n1. Standard 14-inch\n2. Performance 16-inch"),
                    (ChatSender.Visitor, "1"),
                    (ChatSender.Assistant, "Why do you need it?"),
                    (ChatSender.Visitor, "My current laptop is five years old."),
                    (ChatSender.Assistant, "Here is your request for New laptop:\n• Model: Standard 14-inch\n• Why do you need it?: My current laptop is five years old.\n\nReply \"yes\" to send it or \"no\" to cancel."),
                    (ChatSender.Visitor, "yes"),
                    (ChatSender.Assistant, $"Your request {request.Number} has been sent. You can follow it here or in the portal under My tickets."),
                };
            var at = start;
            foreach (var (sender, text) in lines)
            {
                at = at.AddSeconds(sender == ChatSender.Visitor ? 25 : 2);
                db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = sender, Body = text, ServiceCitations = sender == ChatSender.Assistant && at == start.AddSeconds(27) ? [laptop.Id] : null, CreatedAt = at });
            }

            db.ChatMessages.Add(new ChatMessage { SessionId = session.Id, Sender = ChatSender.System, Body = string.Empty, Event = Zelvo.Channels.ChatEvents.Ended, CreatedAt = session.EndedAt!.Value });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (request is not null && widget is not null)
        {
            // The sample request came in by the chat (a ticket's channel is otherwise fixed when it is made).
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE tickets SET channel = 'Chat' WHERE id = {request.Id}", cancellationToken).ConfigureAwait(false);
        }
    }
}
