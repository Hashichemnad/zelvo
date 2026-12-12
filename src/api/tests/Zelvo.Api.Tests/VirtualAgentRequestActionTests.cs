using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Ai;
using Zelvo.Api.Channels;
using Zelvo.Api.Conversations;
using Zelvo.Api.Identity;
using Zelvo.Data.Auditing;
using Zelvo.Data.Channels;
using Zelvo.Data.Identity;
using Zelvo.Data.Mcp;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;

namespace Zelvo.Api.Tests;

/// <summary>
/// Catalog requests by conversation and approved actions of the virtual agent (module 23, task V2)
/// against PostgreSQL, a fake AI provider, fake messaging providers and a fake REST API.
/// </summary>
public sealed partial class VirtualAgentRequestActionTests : IAsyncDisposable
{
    private readonly DatabaseFixture _database;
    private readonly FakeMessagingClients _providers = new();
    private readonly FakeConnectorClients _systems = new();
    private readonly CapturingEmailSender _email = new();
    private readonly ApiFactory _factory;

    public VirtualAgentRequestActionTests(DatabaseFixture database)
    {
        _database = database;
        _factory = ApiFactory.ForDatabase(database).WithMessaging(_providers).WithConnectors(_systems).WithEmailSender(_email).WithLocalAi()
            .WithSetting("Ai:AllowInsecureHttp", "true").WithSetting("AttachmentScanning:Enabled", "false");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static JsonObject Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    private async Task<HttpClient> AdminWithAiAsync(Tenant tenant, FakeAiProvider fake)
    {
        var admin = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var provider = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/providers",
            new { name = "Local model", kind = "OpenAICompatible", endpoint = new Uri(fake.Url, "v1").ToString() }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/ai/features/{AiFeatures.VirtualAgent}", new { enabled = true, providerId = provider, model = "test-model" });
        return admin;
    }

    private static async Task<Guid> ServiceAsync(HttpClient author, HttpClient reviewer, string code, JsonObject card)
    {
        var id = (await author.SendOkAsync(HttpMethod.Post, "/api/v1/catalog/services", new { code }, HttpStatusCode.Created)).Id();
        var draft = await author.SendOkAsync(HttpMethod.Put, $"/api/v1/catalog/services/{id}/draft", new { card });
        Assert.Empty(draft["problems"]!.AsArray());
        await author.SendOkAsync(HttpMethod.Post, $"/api/v1/catalog/services/{id}/submit");
        await reviewer.SendOkAsync(HttpMethod.Post, $"/api/v1/catalog/services/{id}/approve");
        return id;
    }

    private static async Task<Guid> FormAsync(HttpClient admin, string key, object[] fields)
    {
        var id = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/forms", new
        {
            key, name = new { en = key }, schema = new { elements = fields.Select(f => new { type = "Field", field = f }).ToArray() },
        }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/forms/{id}/publish");
        return id;
    }

    private static async Task<string> LastAnswerAsync(HttpClient visitor, string session) =>
        (string)(await visitor.SendOkAsync(HttpMethod.Get, $"/api/v1/chat/sessions/{session}"))["messages"]!.AsArray().Last(m => (string?)m!["sender"] == "Assistant")!["body"]!;

    private static Task<JsonObject> SayAsync(HttpClient visitor, string session, string text) =>
        visitor.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/sessions/{session}/messages", new { body = text }, HttpStatusCode.Created);

    [Fact]
    public async Task A_laptop_is_requested_by_conversation_with_the_forms_rules_checks_and_a_document()
    {
        var tenant = await _database.CreateTenantAsync("v2req");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "I can request a laptop for you.", "services": ["s1"], "request": "s1", "handover": false}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        using var publisher = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var group = await admin.GroupAsync("IT desk");
        var form = await FormAsync(admin, "laptop", [
            new { key = "model", type = "Dropdown", label = new { en = "Which laptop?", ar = "أي حاسوب؟" }, required = true,
                options = new[] { new { value = "standard", label = new { en = "Standard 14 inch", ar = "قياسي 14 بوصة" } }, new { value = "power", label = new { en = "Power 16 inch", ar = "متقدم 16 بوصة" } } } },
            new { key = "reason", type = "Text", label = new { en = "Why is it needed?", ar = "لماذا تحتاجونه؟" },
                rules = new[] { new { action = "Require", match = "All", conditions = new[] { new { field = "model", @operator = "Equals", value = "power" } } } } },
            new { key = "monitor", type = "Checkbox", label = new { en = "Also a monitor?", ar = "مع شاشة؟" } },
        ]);
        var laptop = await ServiceAsync(admin, publisher, "IT-LAPTOP", new JsonObject
        {
            ["name"] = Text("New laptop", "حاسوب محمول جديد"), ["channels"] = new JsonArray("Portal"), ["access"] = new JsonObject { ["mode"] = "Everyone" },
            ["formId"] = form.ToString(),
            ["documents"] = new JsonArray(new JsonObject { ["key"] = "approval", ["name"] = Text("Manager's approval", "موافقة المدير"), ["required"] = true }),
            ["fulfilment"] = new JsonObject { ["groupId"] = group.ToString() },
        });
        var widget = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/chat/widgets",
            new { name = new { en = "Help" }, groupId = group, onPortal = true, virtualAgent = true }, HttpStatusCode.Created)).Id();
        var requesterUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(requesterUser);

        // The model finds the service and the person wants it: from here Zelvo asks, one question at a time.
        var session = (string)(await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/widgets/{widget}/sessions",
            new { language = "en", message = "I need a new laptop" }, HttpStatusCode.Created))["sessionId"]!;
        var asked = await LastAnswerAsync(requester, session);
        Assert.Contains("Which laptop?", asked, StringComparison.Ordinal);
        Assert.Contains("1. Standard 14 inch", asked, StringComparison.Ordinal);
        var calls = fake.Received.Count;

        // A wrong choice is asked again; the rule makes the reason required for the power model.
        await SayAsync(requester, session, "7");
        var again = await LastAnswerAsync(requester, session);
        Assert.Contains("does not fit", again, StringComparison.Ordinal);
        Assert.Contains("Which laptop?", again, StringComparison.Ordinal);
        await SayAsync(requester, session, "2");
        var reason = await LastAnswerAsync(requester, session);
        Assert.Contains("Why is it needed?", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("skip", reason, StringComparison.Ordinal);
        await SayAsync(requester, session, "Video editing for the media team");
        Assert.Contains("(reply yes or no)", await LastAnswerAsync(requester, session), StringComparison.Ordinal);
        await SayAsync(requester, session, "yes");
        Assert.Contains("Please attach Manager's approval", await LastAnswerAsync(requester, session), StringComparison.Ordinal);

        // The document is a file sent in the chat.
        using (var upload = new MultipartFormDataContent())
        {
            var pdf = new ByteArrayContent([.. "%PDF-1.4\n"u8.ToArray(), .. new byte[40]]);
            pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            upload.Add(pdf, "file", "approval.pdf");
            using var sent = await requester.PostAsync(new Uri($"/api/v1/chat/sessions/{session}/files", UriKind.Relative), upload, Ct);
            Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        }

        var summary = await LastAnswerAsync(requester, session);
        Assert.Contains("• Which laptop?: Power 16 inch", summary, StringComparison.Ordinal);
        Assert.Contains("• Also a monitor?: yes", summary, StringComparison.Ordinal);
        Assert.Contains("Reply \"yes\" to send it", summary, StringComparison.Ordinal);
        await SayAsync(requester, session, "yes");
        var sentText = await LastAnswerAsync(requester, session);
        var number = NumberPattern().Match(sentText).Value;
        Assert.StartsWith("REQ-", number, StringComparison.Ordinal);
        // The model was asked only once: the questions were Zelvo's.
        Assert.Equal(calls, fake.Received.Count);

        await using var db = TestData.AppContext(_database, tenant);
        var ticket = await db.Tickets.SingleAsync(t => t.Number == number, Ct);
        Assert.Equal((requesterUser.Id, TicketChannel.Chat, (Guid?)group), (ticket.RequesterId, ticket.Channel, ticket.GroupId));
        var answers = await db.TicketFormResponses.SingleAsync(r => r.TicketId == ticket.Id, Ct);
        Assert.Contains("power", answers.Answers, StringComparison.Ordinal);
        Assert.True(await db.TicketAttachments.AnyAsync(a => a.TicketId == ticket.Id && a.FileName == "approval.pdf", Ct));
        Assert.Equal(laptop, (await db.ServiceRequests.SingleAsync(r => r.TicketId == ticket.Id, Ct)).ServiceId);
    }

    [Fact]
    public async Task On_WhatsApp_a_form_with_a_signature_sends_the_link_to_the_full_form_and_visitors_are_asked_to_sign_in()
    {
        var tenant = await _database.CreateTenantAsync("v2wa");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "You can request it.", "services": ["s1"], "request": "s1"}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        using var publisher = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var group = await admin.GroupAsync("Desk");
        var form = await FormAsync(admin, "consent", [new { key = "sign", type = "Signature", label = new { en = "Signature", ar = "التوقيع" }, required = true }]);
        var service = await ServiceAsync(admin, publisher, "HR-LETTER", new JsonObject
        {
            ["name"] = Text("Salary letter", "شهادة راتب"), ["channels"] = new JsonArray("Portal"), ["access"] = new JsonObject { ["mode"] = "Public" }, ["formId"] = form.ToString(),
        });
        var appSecret = MessagingApi.Secret("app");
        var channel = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/messaging/channels", new
        {
            name = "Care", kind = "WhatsApp", provider = "WhatsAppCloud", accountId = "1098765432", sender = "+97142345678",
            credential = MessagingApi.Secret("wa"), appSecret, groupId = group, virtualAgent = true,
        }, HttpStatusCode.Created)).Id();
        var known = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await _database.ExecuteAsOwnerAsync("UPDATE users SET phone = '+971501110000' WHERE id = @u", ("u", known.Id));
        using var meta = _factory.ForTenant(tenant);

        await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971501110000", "wamid.r1", MessagingApi.TextContent("I need a salary letter")), appSecret);
        await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971509990000", "wamid.r2", MessagingApi.TextContent("I need a salary letter")), appSecret);
        await _factory.Services.GetRequiredService<VirtualAgentJobs>().RunOnceAsync(Ct);
        await _factory.RunMessagingAsync(tenant);
        Assert.Contains(_providers.SentTo("+971501110000"), s => s.Message.Text!.Contains($"/en/catalog/{service}/request", StringComparison.Ordinal) && s.Message.Text.Contains("full form", StringComparison.Ordinal));
        Assert.Contains(_providers.SentTo("+971509990000"), s => s.Message.Text!.Contains("sign in", StringComparison.Ordinal));
        await using var db = TestData.AppContext(_database, tenant);
        Assert.Equal(0, await db.Tickets.CountAsync(Ct));
    }

    [Fact]
    public async Task A_password_reset_on_WhatsApp_needs_the_code_sent_to_the_persons_email_and_their_yes()
    {
        var tenant = await _database.CreateTenantAsync("v2pw");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "I can reset your password.", "action": "a1", "handover": false}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        var group = await admin.GroupAsync("Desk");
        _systems.RestBody = """{"status":"sent","to":"your work email"}""";
        var connector = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/connectors", new
        {
            name = "Directory", kind = "Rest", credential = MessagingApi.Secret("dir"),
            rest = new JsonObject
            {
                ["baseUrl"] = "https://directory.entity.example.ae/api", ["auth"] = "Bearer",
                ["operations"] = new JsonArray(new JsonObject
                {
                    ["key"] = "password-reset", ["name"] = Text("Reset password", "إعادة تعيين كلمة المرور"), ["method"] = "POST",
                    ["path"] = "/employees/{{requester.employeeId}}/password-reset", ["body"] = """{"email":"{{requester.email}}"}""",
                    ["results"] = new JsonArray(new JsonObject { ["key"] = "status", ["name"] = Text("Reset link", "رابط إعادة التعيين"), ["path"] = "status" }),
                }),
            },
        }, HttpStatusCode.Created)).Id();

        // Administrators list the action; visitors are not offered sensitive ones.
        var action = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/virtual-agent/actions", new
        {
            key = "password_reset", name = new { en = "reset your password", ar = "إعادة تعيين كلمة المرور" },
            description = new { en = "Sends a password reset link to the person's work email.", ar = "يرسل رابط إعادة تعيين كلمة المرور إلى البريد الإلكتروني للعمل." },
            kind = "Connector", connectorId = connector, operation = "password-reset", sensitive = true, approval = "PersonConfirms",
        }, HttpStatusCode.Created);
        Assert.Equal(Permissions.VirtualAgentApprove, (string?)action["approverPermission"]);
        using (var bad = await admin.SendAsync(HttpMethod.Post, "/api/v1/ai/virtual-agent/actions", new
        {
            key = "loose", name = new { en = "x" }, kind = "Connector", connectorId = connector, operation = "password-reset", sensitive = true, signedInOnly = false,
        }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        var appSecret = MessagingApi.Secret("app");
        var channel = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/messaging/channels", new
        {
            name = "Care", kind = "WhatsApp", provider = "WhatsAppCloud", accountId = "1098765432", sender = "+97142345678",
            credential = MessagingApi.Secret("wa"), appSecret, groupId = group, virtualAgent = true,
        }, HttpStatusCode.Created)).Id();
        var person = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await _database.ExecuteAsOwnerAsync("UPDATE users SET phone = '+971502220000', employee_id = 'E-1042' WHERE id = @u", ("u", person.Id));
        using var meta = _factory.ForTenant(tenant);
        var n = 0;
        async Task<string> WriteAsync(string text)
        {
            _providers.Sent.Clear();
            await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971502220000", $"wamid.p{++n}", MessagingApi.TextContent(text)), appSecret);
            await _factory.Services.GetRequiredService<VirtualAgentJobs>().RunOnceAsync(Ct);
            await _factory.RunMessagingAsync(tenant);
            return string.Join("\n", _providers.SentTo("+971502220000").Select(s => s.Message.Text));
        }

        // 1. Asked for: a code goes to her email (never WhatsApp), and only its hash is kept.
        Assert.Contains("sent a code to your email", await WriteAsync("I forgot my password"), StringComparison.Ordinal);
        await _factory.DeliverNotificationsAsync(tenant);
        var email = Assert.Single(_email.Sent, m => m.To == person.Email);
        var code = CodePattern().Match(email.Text).Value;
        Assert.Equal(6, code.Length);
        await using (var db = TestData.AppContext(_database, tenant))
        {
            var delivery = await db.NotificationDeliveries.SingleAsync(d => d.EventType == NotificationEvents.AssistantCode, Ct);
            Assert.Equal((string.Empty, string.Empty), (delivery.HtmlBody, delivery.TextBody));
            Assert.DoesNotContain(code, (await db.ChatSessions.SingleAsync(Ct)).Collected!, StringComparison.Ordinal);
        }

        // 2. A wrong code, then the right one (Arabic-Indic digits count), then her yes: the directory is called with her employee number.
        Assert.Contains("not right", await WriteAsync("000000" == code ? "111111" : "000000"), StringComparison.Ordinal);
        Assert.Empty(_systems.RestCalls);
        var arabicDigits = string.Concat(code.Select(c => (char)('٠' + (c - '0'))));
        Assert.Contains("Reply \"yes\" to go ahead", await WriteAsync(arabicDigits), StringComparison.Ordinal);
        Assert.Contains("Reset link: sent", await WriteAsync("yes"), StringComparison.Ordinal);
        var call = Assert.Single(_systems.RestCalls);
        Assert.EndsWith("/employees/E-1042/password-reset", call.Url.AbsolutePath, StringComparison.Ordinal);

        await using var check = TestData.AppContext(_database, tenant);
        var record = await check.McpActions.SingleAsync(Ct);
        Assert.Equal((McpActionStatus.Succeeded, (Guid?)person.Id, "va_password_reset", false), (record.Status, record.OnBehalfOfId, record.Tool, record.ApprovalRequired));
        var audit = await check.AuditEvents.AsNoTracking().Where(e => e.Action == "channels.virtual-agent.action").SingleAsync(Ct);
        Assert.Equal(AuditActorType.AiAgent, audit.ActorType);
        Assert.Contains(person.Id.ToString(), audit.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_WhatsApp_the_one_time_sign_in_link_proves_the_person_instead_of_the_code()
    {
        // Task M4 (decision 22): the sign-in link sent with the code; only the conversation's person proves it, once.
        var tenant = await _database.CreateTenantAsync("m4link");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "I can reset your password.", "action": "a1", "handover": false}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        var group = await admin.GroupAsync("Desk");
        _systems.RestBody = """{"status":"sent"}""";
        var connector = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/connectors", new
        {
            name = "Directory", kind = "Rest", credential = MessagingApi.Secret("dir"),
            rest = new JsonObject
            {
                ["baseUrl"] = "https://directory.entity.example.ae/api", ["auth"] = "Bearer",
                ["operations"] = new JsonArray(new JsonObject
                {
                    ["key"] = "password-reset", ["name"] = Text("Reset password", "إعادة تعيين كلمة المرور"), ["method"] = "POST",
                    ["path"] = "/employees/{{requester.employeeId}}/password-reset",
                    ["results"] = new JsonArray(new JsonObject { ["key"] = "status", ["name"] = Text("Reset link", "رابط إعادة التعيين"), ["path"] = "status" }),
                }),
            },
        }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/virtual-agent/actions", new
        {
            key = "password_reset", name = new { en = "reset your password", ar = "إعادة تعيين كلمة المرور" },
            kind = "Connector", connectorId = connector, operation = "password-reset", sensitive = true, approval = "PersonConfirms",
        }, HttpStatusCode.Created);
        var appSecret = MessagingApi.Secret("app");
        var channel = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/messaging/channels", new
        {
            name = "Care", kind = "WhatsApp", provider = "WhatsAppCloud", accountId = "1098765432", sender = "+97142345678",
            credential = MessagingApi.Secret("wa"), appSecret, groupId = group, virtualAgent = true,
        }, HttpStatusCode.Created)).Id();
        var person = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await _database.ExecuteAsOwnerAsync("UPDATE users SET phone = '+971502220001', employee_id = 'E-2042' WHERE id = @u", ("u", person.Id));
        using var meta = _factory.ForTenant(tenant);
        var n = 0;
        async Task<string> WriteAsync(string text)
        {
            _providers.Sent.Clear();
            await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971502220001", $"wamid.l{++n}", MessagingApi.TextContent(text)), appSecret);
            await _factory.Services.GetRequiredService<VirtualAgentJobs>().RunOnceAsync(Ct);
            await _factory.RunMessagingAsync(tenant);
            return string.Join("\n", _providers.SentTo("+971502220001").Select(s => s.Message.Text));
        }

        var asked = await WriteAsync("I forgot my password");
        Assert.Contains("sent a code to your email", asked, StringComparison.Ordinal);
        var token = LinkPattern().Match(asked).Groups[1].Value;
        Assert.NotEmpty(token);
        await using (var db = TestData.AppContext(_database, tenant))
        {
            // Only the hash of the link's secret is kept.
            Assert.DoesNotContain(token.Split('.')[1], (await db.ChatSessions.SingleAsync(Ct)).Collected!, StringComparison.Ordinal);
        }

        // Someone else signed in: refused, and the link is used up.
        var other = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using (var stranger = _factory.ForTenant(tenant).As(other, mfa: false))
        using (var refused = await stranger.SendAsync(HttpMethod.Post, "/api/v1/assistant/verify", new { token }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var owner = _factory.ForTenant(tenant).As(person, mfa: false);
        using (var used = await owner.SendAsync(HttpMethod.Post, "/api/v1/assistant/verify", new { token }))
        {
            Assert.Equal(HttpStatusCode.NotFound, used.StatusCode);
        }

        // Asked again: a new link; the person signs in and the conversation goes on to the confirmation.
        Assert.Contains("cancelled", (await WriteAsync("cancel")).ToLowerInvariant(), StringComparison.Ordinal);
        var again = LinkPattern().Match(await WriteAsync("I forgot my password")).Groups[1].Value;
        _providers.Sent.Clear();
        var proven = await owner.SendOkAsync(HttpMethod.Post, "/api/v1/assistant/verify", new { token = again });
        Assert.True((bool)proven["proven"]!);
        await _factory.RunMessagingAsync(tenant);
        var told = string.Join("\n", _providers.SentTo("+971502220001").Select(s => s.Message.Text));
        Assert.Contains("identity is confirmed", told, StringComparison.Ordinal);
        Assert.Contains("Reply \"yes\" to go ahead", told, StringComparison.Ordinal);
        Assert.Contains("Reset link: sent", await WriteAsync("yes"), StringComparison.Ordinal);
        Assert.Single(_systems.RestCalls);

        await using var check = TestData.AppContext(_database, tenant);
        var audits = await check.AuditEvents.AsNoTracking().Where(e => e.Action.StartsWith("channels.virtual-agent.link") || e.Action == "channels.virtual-agent.identity-proven")
            .Select(e => e.Action).ToListAsync(Ct);
        Assert.Contains("channels.virtual-agent.link-other-person", audits);
        Assert.Contains("channels.virtual-agent.link-refused", audits);
        Assert.Contains("channels.virtual-agent.identity-proven", audits);
    }

    [Fact]
    public async Task Actions_needing_staff_wait_in_ai_approvals_and_the_person_is_told_the_outcome()
    {
        var tenant = await _database.CreateTenantAsync("v2st");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "I can ask for that.", "action": "a1"}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        var group = await admin.GroupAsync("Desk");
        var connector = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/connectors", new
        {
            name = "Access", kind = "Rest", credential = MessagingApi.Secret("acc"),
            rest = new JsonObject
            {
                ["baseUrl"] = "https://access.entity.example.ae/api", ["auth"] = "Bearer",
                ["operations"] = new JsonArray(new JsonObject { ["key"] = "unlock", ["name"] = Text("Unlock", "فتح"), ["method"] = "POST", ["path"] = "/accounts/{{requester.email}}/unlock" }),
            },
        }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/virtual-agent/actions", new
        {
            key = "unlock_account", name = new { en = "unlock your account", ar = "فتح حسابكم" },
            kind = "Connector", connectorId = connector, operation = "unlock", approval = "StaffApproves",
            inputs = new[] { new { key = "system", label = new { en = "Which system?", ar = "أي نظام؟" }, required = true, maxLength = 50 } },
        }, HttpStatusCode.Created);
        var widget = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/chat/widgets",
            new { name = new { en = "Help" }, groupId = group, onPortal = true, virtualAgent = true }, HttpStatusCode.Created)).Id();
        var requesterUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(requesterUser);
        var leadUser = await _database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        using var lead = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TeamLead);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.Agent);
        _ = leadUser;

        // Visitors are never offered actions meant for known people.
        using var visitor = _factory.ForTenant(tenant);
        await visitor.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/widgets/{widget}/sessions",
            new { name = "Visitor", email = $"v-{Guid.NewGuid():N}@visitors.example.org", language = "en", message = "unlock my account" }, HttpStatusCode.Created);
        Assert.DoesNotContain("unlock your account", fake.Received.Last().Body, StringComparison.Ordinal);

        var session = (string)(await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/widgets/{widget}/sessions",
            new { language = "en", message = "My account is locked" }, HttpStatusCode.Created))["sessionId"]!;
        Assert.Contains("unlock your account", fake.Received.Last().Body, StringComparison.Ordinal);
        Assert.Contains("Which system?", await LastAnswerAsync(requester, session), StringComparison.Ordinal);
        await SayAsync(requester, session, "SAP");
        Assert.Contains("unlock your account (Which system? SAP)", await LastAnswerAsync(requester, session), StringComparison.Ordinal);
        await SayAsync(requester, session, "yes");
        Assert.Contains("member of staff will approve", await LastAnswerAsync(requester, session), StringComparison.Ordinal);
        Assert.Empty(_systems.RestCalls);

        // Agents lack virtualagent.approve; team leads have it.
        Assert.Empty((await agent.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray());
        var waiting = Assert.Single((await lead.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray())!;
        Assert.True((bool)waiting["virtualAgent"]!);
        Assert.Equal(requesterUser.Id, Guid.Parse((string)waiting["onBehalfOf"]!["id"]!));
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{(string)waiting["id"]!}/approve", new { note = "Checked with SAP team" });
        Assert.Single(_systems.RestCalls);
        Assert.Contains("Done: unlock your account.", await LastAnswerAsync(requester, session), StringComparison.Ordinal);
        await using var db = TestData.AppContext(_database, tenant);
        Assert.Equal(McpActionStatus.Succeeded, (await db.McpActions.SingleAsync(Ct)).Status);
    }

    [GeneratedRegex(@"[A-Z]{2,10}-\d{6,}", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"/assistant/verify#([0-9a-f]{32}\.[A-Za-z0-9_-]+)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\b\d{6}\b", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
