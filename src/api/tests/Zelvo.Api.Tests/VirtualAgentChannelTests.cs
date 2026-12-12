using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Ai;
using Zelvo.Api.Channels;
using Zelvo.Api.Conversations;
using Zelvo.Data.Channels;
using Zelvo.Data.Identity;
using Zelvo.Data.Knowledge;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>
/// The virtual agent on every channel (module 23, task V1) against PostgreSQL, a fake AI provider and
/// fake messaging providers: WhatsApp with status checks and handover to the ticket conversation,
/// visitors on WhatsApp, the web chat with service FAQs, files and the summary for the agent.
/// </summary>
public sealed class VirtualAgentChannelTests : IAsyncDisposable
{
    private readonly DatabaseFixture _database;
    private readonly FakeMessagingClients _providers = new();
    private readonly ApiFactory _factory;

    public VirtualAgentChannelTests(DatabaseFixture database)
    {
        _database = database;
        _factory = ApiFactory.ForDatabase(database).WithMessaging(_providers).WithLocalAi()
            .WithSetting("Ai:AllowInsecureHttp", "true").WithSetting("AttachmentScanning:Enabled", "false");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static JsonObject Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    private Task<int> AnswerAsync() => _factory.Services.GetRequiredService<VirtualAgentJobs>().RunOnceAsync(Ct);

    private async Task<HttpClient> AdminWithAiAsync(Tenant tenant, FakeAiProvider fake)
    {
        var admin = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var provider = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/providers",
            new { name = "Local model", kind = "OpenAICompatible", endpoint = new Uri(fake.Url, "v1").ToString() }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/ai/features/{AiFeatures.VirtualAgent}", new { enabled = true, providerId = provider, model = "test-model" });
        return admin;
    }

    private static async Task<(Guid Id, string AppSecret)> WhatsAppAsync(HttpClient admin, Guid group, bool virtualAgent)
    {
        var appSecret = MessagingApi.Secret("app");
        var id = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/messaging/channels", new
        {
            name = "Customer care", kind = "WhatsApp", provider = "WhatsAppCloud", accountId = "1098765432", sender = "+97142345678",
            credential = MessagingApi.Secret("wa"), appSecret, groupId = group, virtualAgent,
        }, HttpStatusCode.Created)).Id();
        return (id, appSecret);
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

    [Fact]
    public async Task On_WhatsApp_the_virtual_agent_answers_first_checks_status_and_hands_over_to_the_ticket_conversation()
    {
        var tenant = await _database.CreateTenantAsync("v1wa");
        await using var fake = await FakeAiProvider.StartAsync();
        using var admin = await AdminWithAiAsync(tenant, fake);
        var agentUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var group = await admin.GroupAsync("Customer care", agentUser);
        var (channel, appSecret) = await WhatsAppAsync(admin, group, virtualAgent: true);
        using var meta = _factory.ForTenant(tenant);

        // A known requester (by phone) with an incident the team works on.
        var requesterUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await _database.ExecuteAsOwnerAsync("UPDATE users SET phone = '+971501234567', display_name = 'Layla Ahmed' WHERE id = @u", ("u", requesterUser.Id));
        using var requester = _factory.ForTenant(tenant).As(requesterUser);
        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Laptop screen flickers" }));
        using var agent = _factory.ForTenant(tenant).As(agentUser);
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/assignment", new { groupId = group, assigneeId = agentUser.Id });
        string number;
        await using (var db = TestData.AppContext(_database, tenant))
        {
            number = await db.Tickets.Where(t => t.Id == incident).Select(t => t.Number).SingleAsync(Ct);
        }

        // 1. A status question: taken by the virtual agent (no ticket), answered in the background from her own tickets.
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal) && !body.Contains("person please", StringComparison.Ordinal)
            ? $$"""{"answer": "Your ticket {{number}} is being handled by the Customer care team.", "articles": [], "services": [], "handover": false}"""
            : body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
                ? """{"answer": "I will pass you to a colleague.", "handover": true, "summary": "Wants the laptop screen replaced, not repaired."}"""
                : null;
        Assert.Equal(HttpStatusCode.OK, await meta.WhatsAppAsync(channel,
            MessagingApi.WhatsAppMessage("1098765432", "971501234567", "wamid.v1", MessagingApi.TextContent($"Where is my ticket {number}?")), appSecret).StatusAsync());
        await using (var db = TestData.AppContext(_database, tenant))
        {
            Assert.Equal(1, await db.Tickets.CountAsync(Ct));
            var session = await db.ChatSessions.SingleAsync(Ct);
            Assert.Equal((ConversationChannel.WhatsApp, ChatState.Assistant, requesterUser.Id), (session.Channel, session.State, session.VisitorUserId));
            Assert.NotNull(session.AnswerDueAt);
            Assert.Equal("virtual-agent", (await db.ChannelMessages.SingleAsync(m => m.Direction == MessageDirection.In, Ct)).Reason);
        }

        Assert.Equal(1, await AnswerAsync());
        var prompt = fake.Received.Last().Body;
        Assert.Contains($"{number}: Laptop screen flickers", prompt, StringComparison.Ordinal);
        Assert.Contains("Customer care", prompt, StringComparison.Ordinal);
        // Never the agent's name, nor her own phone number.
        Assert.DoesNotContain(agentUser.Email, prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("971501234567", prompt, StringComparison.Ordinal);
        await _factory.RunMessagingAsync(tenant);
        Assert.Contains("being handled by the Customer care team", Assert.Single(_providers.SentTo("+971501234567")).Message.Text, StringComparison.Ordinal);

        // 2. She asks for a person: the conversation becomes a WhatsApp incident with the summary and the conversation.
        _providers.Sent.Clear();
        await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971501234567", "wamid.v2", MessagingApi.TextContent("A person please, I want it replaced")), appSecret);
        Assert.Equal(1, await AnswerAsync());
        Ticket handed;
        await using (var db = TestData.AppContext(_database, tenant))
        {
            handed = await db.Tickets.SingleAsync(t => t.Channel == TicketChannel.WhatsApp, Ct);
            Assert.Equal((requesterUser.Id, (Guid?)group), (handed.RequesterId, handed.GroupId));
            Assert.Contains("Virtual agent's summary: Wants the laptop screen replaced", handed.Description, StringComparison.Ordinal);
            Assert.Contains($"Tickets mentioned: {number}", handed.Description, StringComparison.Ordinal);
            Assert.Contains("Layla Ahmed: A person please", handed.Description, StringComparison.Ordinal);
            var session = await db.ChatSessions.SingleAsync(Ct);
            Assert.Equal((ChatState.Ended, (Guid?)handed.Id), (session.State, session.TicketId));
            Assert.Equal(handed.Id, (await db.MessagingContacts.SingleAsync(Ct)).TicketId);
        }

        await _factory.RunMessagingAsync(tenant);
        Assert.Contains(_providers.SentTo("+971501234567"), s => s.Message.Text?.Contains("passed our conversation", StringComparison.Ordinal) == true);

        // 3. Her next message continues the ticket's own conversation (E3), not the virtual agent.
        var calls = fake.Received.Count;
        await meta.WhatsAppAsync(channel, MessagingApi.WhatsAppMessage("1098765432", "971501234567", "wamid.v3", MessagingApi.TextContent("It is the Dell one")), appSecret);
        Assert.Equal(0, await AnswerAsync());
        Assert.Equal(calls, fake.Received.Count);
        var comments = (await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{handed.Id}/comments"))["items"]!.AsArray();
        Assert.Equal("It is the Dell one", (string?)Assert.Single(comments)!["body"]);
    }

    [Fact]
    public async Task Unknown_numbers_are_visitors_and_the_switch_is_off_by_default()
    {
        var tenant = await _database.CreateTenantAsync("v1wv");
        await using var fake = await FakeAiProvider.StartAsync();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
            ? """{"answer": "مواعيد العمل من الاثنين إلى الخميس.", "articles": ["KB-000003"], "handover": false}""" : null;
        using var admin = await AdminWithAiAsync(tenant, fake);
        var group = await admin.GroupAsync("Desk");
        await PublishArticleAsync(tenant, "KB-000003", "Opening hours", "Monday to Thursday, 7:30 to 15:30.", "مواعيد العمل");
        using var meta = _factory.ForTenant(tenant);

        // Off by default: E3 raises the ticket as before.
        var (off, offSecret) = await WhatsAppAsync(admin, group, virtualAgent: false);
        Assert.False((bool)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/messaging/channels/{off}"))["virtualAgent"]!);
        await meta.WhatsAppAsync(off, MessagingApi.WhatsAppMessage("1098765432", "971509998888", "wamid.o1", MessagingApi.TextContent("ما هي مواعيد العمل؟")), offSecret);
        await using (var db = TestData.AppContext(_database, tenant))
        {
            Assert.Equal(1, await db.Tickets.CountAsync(Ct));
            Assert.Empty(await db.ChatSessions.ToListAsync(Ct));
        }

        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/messaging/channels/{off}", new { virtualAgent = true });
        await meta.WhatsAppAsync(off, MessagingApi.WhatsAppMessage("1098765432", "971507776666", "wamid.o2", MessagingApi.TextContent("ما هي مواعيد العمل؟")), offSecret);
        Assert.Equal(1, await AnswerAsync());
        var prompt = fake.Received.Last().Body;
        // A visitor: no tickets of theirs, answered in Arabic, external article cited with its link.
        Assert.DoesNotContain("my-tickets", prompt, StringComparison.Ordinal);
        Assert.Contains("Arabic", prompt, StringComparison.Ordinal);
        await _factory.RunMessagingAsync(tenant);
        var sent = Assert.Single(_providers.SentTo("+971507776666")).Message.Text!;
        Assert.Contains("مواعيد العمل", sent, StringComparison.Ordinal);
        Assert.Contains("المصادر:", sent, StringComparison.Ordinal);
        Assert.Contains("/ar/help/articles/", sent, StringComparison.Ordinal);
        await using (var db = TestData.AppContext(_database, tenant))
        {
            // Visitors get no account until a person takes over.
            Assert.Null(await db.Users.FirstOrDefaultAsync(u => u.Phone == "+971507776666", Ct));
            Assert.Equal(LocalizedText.Arabic, (await db.ChatSessions.SingleAsync(Ct)).Language);
        }
    }

    [Fact]
    public async Task The_web_chat_answers_from_service_faqs_takes_files_and_gives_the_agent_a_summary()
    {
        var tenant = await _database.CreateTenantAsync("v1web");
        await using var fake = await FakeAiProvider.StartAsync();
        using var admin = await AdminWithAiAsync(tenant, fake);
        using var publisher = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var agentUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        using var agent = _factory.ForTenant(tenant).As(agentUser);
        var group = await admin.GroupAsync("Desk", agentUser);
        var parking = await ServiceAsync(admin, publisher, "PRK-1", new JsonObject
        {
            ["name"] = Text("Parking permit", "تصريح موقف"), ["summary"] = Text("A permit for the staff car park.", "تصريح لموقف الموظفين."),
            ["channels"] = new JsonArray("Portal"), ["access"] = new JsonObject { ["mode"] = "Public" },
            ["faq"] = new JsonArray(new JsonObject { ["question"] = Text("How long is a parking permit valid?", "ما مدة صلاحية التصريح؟"), ["answer"] = Text("One year from approval.", "سنة من الاعتماد.") }),
        });
        var hidden = await ServiceAsync(admin, publisher, "SEC-1", new JsonObject
        {
            ["name"] = Text("Secret parking for executives", "موقف سري"), ["channels"] = new JsonArray("Portal"),
            ["access"] = new JsonObject { ["mode"] = "Restricted", ["roleKeys"] = new JsonArray("executive-auditor") },
            ["faq"] = new JsonArray(new JsonObject { ["question"] = Text("Is parking free?", "هل الموقف مجاني؟"), ["answer"] = Text("Yes for executives.", "نعم.") }),
        });
        var widget = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/chat/widgets",
            new { name = new { en = "Help" }, groupId = group, onPortal = true, virtualAgent = true }, HttpStatusCode.Created)).Id();
        fake.Respond = body => body.Contains("Task: virtualAgent.", StringComparison.Ordinal) && !body.Contains("I lost my permit", StringComparison.Ordinal)
            ? """{"answer": "A parking permit is valid for one year from approval.", "articles": [], "services": ["s1"], "handover": false}"""
            : body.Contains("Task: virtualAgent.", StringComparison.Ordinal)
                ? """{"answer": "Let me find a colleague.", "handover": true, "summary": "Lost the permit and sent a photo of the receipt."}"""
                : null;

        using var visitor = _factory.ForTenant(tenant);
        var start = await visitor.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/widgets/{widget}/sessions",
            new { name = "Visitor", email = $"v-{Guid.NewGuid():N}@visitors.example.org", language = "en", message = "How long is a parking permit valid?" }, HttpStatusCode.Created);
        var session = (string)start["sessionId"]!;
        visitor.DefaultRequestHeaders.Add(ChatEndpoints.TokenHeader, (string)start["token"]!);
        var answer = (await visitor.SendOkAsync(HttpMethod.Get, $"/api/v1/chat/sessions/{session}"))["messages"]!.AsArray().Last()!;
        Assert.Equal("Assistant", (string?)answer["sender"]);
        Assert.Equal(("PRK-1", parking), ((string?)answer["services"]![0]!["code"], Guid.Parse((string)answer["services"]![0]!["id"]!)));
        var prompt = fake.Received.Last().Body;
        Assert.Contains("One year from approval.", prompt, StringComparison.Ordinal);
        // Hidden services never reach the model.
        Assert.DoesNotContain("Yes for executives", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(hidden.ToString(), prompt, StringComparison.Ordinal);

        // A photo from the camera: checked, kept with the chat.
        using var form = new MultipartFormDataContent();
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[32]]);
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "file", "receipt.png");
        using (var upload = await visitor.PostAsync(new Uri($"/api/v1/chat/sessions/{session}/files", UriKind.Relative), form, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        }

        using var notPng = new MultipartFormDataContent { { new ByteArrayContent("not an image"u8.ToArray()), "file", "fake.png" } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await visitor.PostAsync(new Uri($"/api/v1/chat/sessions/{session}/files", UriKind.Relative), notPng, Ct)).StatusCode);

        // With the agent online, the handover queues the chat; the agent sees the summary, the visitor does not.
        await agent.SendOkAsync(HttpMethod.Put, "/api/v1/me/availability", new { available = true });
        await visitor.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/sessions/{session}/messages", new { body = "I lost my permit" }, HttpStatusCode.Created);
        var visitorView = await visitor.SendOkAsync(HttpMethod.Get, $"/api/v1/chat/sessions/{session}");
        Assert.Equal("Waiting", (string?)visitorView["state"]);
        Assert.DoesNotContain(visitorView["messages"]!.AsArray(), m => (string?)m!["event"] == "summary");
        var file = visitorView["messages"]!.AsArray().Single(m => m!["file"] is JsonObject)!["file"]!;
        Assert.Equal(("receipt.png", true), ((string?)file["fileName"], (bool)file["downloadable"]!));
        var agentView = await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/chat/sessions/{session}/agent");
        var summary = (string)agentView["messages"]!.AsArray().Single(m => (string?)m!["event"] == "summary")!["body"]!;
        Assert.Contains("Virtual agent's summary: Lost the permit", summary, StringComparison.Ordinal);
        Assert.Contains("Services: PRK-1 Parking permit", summary, StringComparison.Ordinal);
        Assert.Contains("Files sent: 1", summary, StringComparison.Ordinal);
        using (var download = await agent.GetAsync(new Uri($"/api/v1/chat/sessions/{session}/agent/files/{(string)file["id"]!}", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        }

        // The ticket made from the chat takes the file, with the comment of its message.
        await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/sessions/{session}/accept");

        // Task M4: the agent sends a file back; only the agent who has the chat may, and the visitor downloads it.
        MultipartFormDataContent Png(string name)
        {
            var content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[32]]);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return new MultipartFormDataContent { { content, "file", name } };
        }

        var colleagueUser = await _database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        using (var colleague = _factory.ForTenant(tenant).As(colleagueUser))
        using (var notYours = Png("form.png"))
        using (var refused = await colleague.PostAsync(new Uri($"/api/v1/chat/sessions/{session}/agent/files", UriKind.Relative), notYours, Ct))
        {
            Assert.True(refused.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound, refused.StatusCode.ToString());
        }

        using (var agentForm = Png("replacement-form.png"))
        using (var sent = await agent.PostAsync(new Uri($"/api/v1/chat/sessions/{session}/agent/files", UriKind.Relative), agentForm, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        }

        var agentFile = (await visitor.SendOkAsync(HttpMethod.Get, $"/api/v1/chat/sessions/{session}"))["messages"]!.AsArray()
            .Single(m => m!["file"] is JsonObject f && (string?)f["fileName"] == "replacement-form.png")!;
        Assert.Equal("Agent", (string?)agentFile["sender"]);
        using (var visitorDownload = await visitor.GetAsync(new Uri($"/api/v1/chat/sessions/{session}/files/{(string)agentFile["file"]!["id"]!}", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, visitorDownload.StatusCode);
        }

        await using (var audits = TestData.AppContext(_database, tenant))
        {
            Assert.True(await audits.AuditEvents.AnyAsync(e => e.Action == "channels.chat.agent-file-sent", Ct));
        }

        var made = await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/chat/sessions/{session}/ticket", new { title = "Lost parking permit" });
        var ticketId = Guid.Parse((string)made["ticketId"]!);
        await using var db = TestData.AppContext(_database, tenant);
        var moved = await db.TicketAttachments.Where(a => a.TicketId == ticketId).OrderBy(a => a.FileName).ToListAsync(Ct);
        Assert.Equal(["receipt.png", "replacement-form.png"], moved.Select(a => a.FileName).Order().ToArray());
        Assert.All(moved, a => Assert.NotNull(a.CommentId));
    }

    private async Task PublishArticleAsync(Tenant tenant, string number, string title, string body, string arabicTitle)
    {
        await using var db = TestData.AppContext(_database, tenant);
        var now = DateTimeOffset.UtcNow;
        var article = new KbArticle { Number = number, Sequence = int.Parse(number[3..], System.Globalization.CultureInfo.InvariantCulture), Visibility = ArticleVisibility.External, CreatedAt = now, UpdatedAt = now };
        var version = new KbArticleVersion
        {
            ArticleId = article.Id, Number = 1, Title = new LocalizedText(title, arabicTitle), Body = new LocalizedText(body, null), Visibility = ArticleVisibility.External,
            State = ArticleVersionState.Published, PublishedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.KbArticles.Add(article);
        db.KbArticleVersions.Add(version);
        await db.SaveChangesAsync(Ct);
        article.PublishedVersionId = version.Id;
        article.State = ArticleState.Published;
        article.PublishedAt = now;
        await db.SaveChangesAsync(Ct);
    }
}
