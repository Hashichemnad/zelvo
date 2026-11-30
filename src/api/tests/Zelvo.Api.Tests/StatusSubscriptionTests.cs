using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zelvo.Api.StatusPage;
using Zelvo.Data.Channels;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Notifications;

namespace Zelvo.Api.Tests;

/// <summary>Status page subscriptions, their messages, the static copy and alert group suggestions (module 26, task N4), against PostgreSQL.</summary>
public sealed partial class StatusSubscriptionTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly CapturingEmailSender _email = new();
    private readonly RecordingSnapshotTarget _snapshots = new();
    private ApiFactory? _factory;

    private ApiFactory Factory => _factory ??= ApiFactory.ForDatabase(database).WithEmailSender(_email)
        .WithServices(services => services.AddSingleton<IStatusSnapshotTarget>(_snapshots));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory?.DisposeAsync() ?? ValueTask.CompletedTask;

    private sealed class RecordingSnapshotTarget : IStatusSnapshotTarget
    {
        public List<(string Tenant, IReadOnlyList<SnapshotFile> Files)> Published { get; } = [];

        public Task PublishAsync(string tenant, IReadOnlyList<SnapshotFile> files, CancellationToken cancellationToken)
        {
            Published.Add((tenant, files));
            return Task.CompletedTask;
        }
    }

    private sealed record SetUp(HttpClient Admin, HttpClient Visitor, Zelvo.Data.Tenancy.Tenant Tenant, Guid Server, Guid Payments, Guid Permits) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            Visitor.Dispose();
        }
    }

    private async Task<SetUp> SetUpAsync(string prefix)
    {
        var tenant = await database.CreateTenantAsync(prefix);
        var admin = await Factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var classes = await admin.StandardClassesAsync();
        var types = await admin.TypesAsync();
        var server = await admin.ItemAsync(classes["server"], $"srv-{prefix}", new { hostName = $"srv-{prefix}" });
        var payments = await admin.ItemAsync(classes["business-service"], "Online payments");
        var permits = await admin.ItemAsync(classes["business-service"], "Permits");
        await admin.RelateAsync(payments, types["depends-on"], server);
        async Task<Guid> ComponentAsync(Guid item, string en, string ar) => Guid.Parse((string)(await admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-page/components",
            new { configurationItemId = item, name = new { en, ar } }, HttpStatusCode.Created))["id"]!);
        var paymentsComponent = await ComponentAsync(payments, "Online payments", "المدفوعات الإلكترونية");
        var permitsComponent = await ComponentAsync(permits, "Permits", "التصاريح");
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = true });
        return new SetUp(admin, Factory.ForTenant(tenant), tenant, server, paymentsComponent, permitsComponent);
    }

    private StatusDeliveryJob Job() => new(
        Factory.Services.GetRequiredService<IServiceScopeFactory>(), Factory.Services.GetRequiredService<NotificationOptions>(),
        NullLogger<StatusDeliveryJob>.Instance, TimeProvider.System);

    private Task<StatusJobRun?> StatusJobAsync(SetUp setUp) =>
        Factory.Services.GetRequiredService<StatusPageJobs>().RunTenantAsync(setUp.Tenant.Id, setUp.Tenant.Slug, DateTimeOffset.UtcNow, Ct);

    private static Task<JsonObject> NoticeAsync(SetUp setUp, Guid component, string title) =>
        setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-incidents", new
        {
            title = new { en = title, ar = "تعذّر الدفع" }, body = new { en = "We are looking into it.", ar = "نعمل على التحقق." }, componentIds = new[] { component },
        }, HttpStatusCode.Created);

    [GeneratedRegex(@"confirm\?token=([0-9a-f]{64})")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"unsubscribe\?token=([0-9a-f]{64})")]
    private static partial Regex UnsubscribePattern();

    [Fact]
    public async Task Email_subscribers_confirm_by_link_get_updates_in_their_language_and_unsubscribe_in_one_click()
    {
        using var setUp = await SetUpAsync("n4mail");
        var address = $"visitor-{Guid.NewGuid():N}@example.test";
        var asked = await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { address, language = "ar", componentIds = new[] { setUp.Payments } }, HttpStatusCode.Accepted);
        Assert.Equal("link", (string?)asked["confirmWith"]);

        await Job().RunOnceAsync(Ct);
        var confirmation = Assert.Single(_email.Sent, m => m.To == address);
        Assert.Equal("ar", confirmation.Language);
        var token = TokenPattern().Match(confirmation.Text).Groups[1].Value;
        // Updates wait for the confirmation.
        await NoticeAsync(setUp, setUp.Payments, "Payments failing");
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            Assert.False(await db.StatusDeliveries.AnyAsync(d => d.Kind == StatusDeliveryKind.Update, Ct));
            Assert.Null((await db.StatusDeliveries.SingleAsync(Ct)).Token);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/confirm", new { token = new string('0', 64) })).StatusCode);
        Assert.Equal("Active", (string?)(await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/confirm", new { token }))["state"]);

        // An update of a followed component reaches them, in Arabic, with the unsubscribe link; one of another component does not.
        var notice = await NoticeAsync(setUp, setUp.Payments, "Payments failing again");
        await NoticeAsync(setUp, setUp.Permits, "Permits slow");
        await Job().RunOnceAsync(Ct);
        var update = _email.Sent.Last(m => m.To == address);
        Assert.Contains("تعذّر الدفع", update.Subject, StringComparison.Ordinal);
        Assert.Contains("نعمل على التحقق.", update.Text, StringComparison.Ordinal);
        var unsubscribe = UnsubscribePattern().Match(update.Text).Groups[1].Value;
        Assert.NotEmpty(unsubscribe);
        Assert.DoesNotContain(token, update.Text, StringComparison.Ordinal);

        // Counts for staff never show the address.
        var counts = await setUp.Admin.SendOkAsync(HttpMethod.Get, "/api/v1/status-page/subscribers");
        Assert.Equal(1, (int)counts["channels"]![0]!["active"]!);
        Assert.DoesNotContain(address, counts.ToJsonString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NoContent, (await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/unsubscribe", new { token = unsubscribe })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/unsubscribe", new { token = unsubscribe })).StatusCode);
        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/status-incidents/{notice["id"]}/updates", new { state = "Resolved", body = new { en = "Fixed." } }, HttpStatusCode.Created);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            Assert.False(await db.StatusSubscribers.AnyAsync(Ct));
            Assert.False(await db.StatusDeliveries.AnyAsync(Ct));
        }

        // The address's audit entries are masked.
        Assert.DoesNotContain(await database.AuditAsync(setUp.Tenant), e => e.Metadata?.Contains(address, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Sms_subscribers_confirm_with_a_code_and_get_updates_through_the_sms_channel()
    {
        using var setUp = await SetUpAsync("n4sms");
        Assert.Equal(HttpStatusCode.Conflict, (await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { channel = "Sms", address = "050 123 4567" })).StatusCode);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            db.MessagingChannels.Add(new MessagingChannel { Name = "SMS", Kind = MessagingKind.Sms, Provider = MessagingProvider.Twilio });
            await db.SaveChangesAsync(Ct);
        }

        Assert.Contains("Sms", (await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status"))["subscriptionChannels"]!.AsArray().Select(c => (string?)c));
        var asked = await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { channel = "Sms", address = "050 123 4567" }, HttpStatusCode.Accepted);
        Assert.Equal("code", (string?)asked["confirmWith"]);
        await Job().RunOnceAsync(Ct);
        string code;
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var message = await db.ChannelMessages.SingleAsync(Ct);
            Assert.Equal("+971501234567", message.Address);
            code = Regex.Match(message.Text!, @"\d{6}").Value;
        }

        var id = (string)asked["subscriptionId"]!;
        var wrong = code == "000000" ? "111111" : "000000";
        Assert.Equal(HttpStatusCode.NotFound, (await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/confirm", new { subscriptionId = id, code = wrong })).StatusCode);
        Assert.Equal("Active", (string?)(await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/confirm", new { subscriptionId = id, code }))["state"]);

        await NoticeAsync(setUp, setUp.Permits, "Permits slow");
        await Job().RunOnceAsync(Ct);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var update = await db.ChannelMessages.OrderByDescending(m => m.Id).FirstAsync(Ct);
            Assert.Contains("Permits slow", update.Text, StringComparison.Ordinal);
            Assert.Contains("/en/status/unsubscribe?token=", update.Text, StringComparison.Ordinal);
            Assert.Equal(update.Id, (await db.StatusDeliveries.SingleAsync(d => d.Kind == StatusDeliveryKind.Update, Ct)).ChannelMessageId);
        }

        // Five wrong codes in a row and a pending subscription stops accepting them.
        var other = await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { channel = "Sms", address = "+971 50 765 4321" }, HttpStatusCode.Accepted);
        for (var i = 0; i < StatusSubscriptions.MaxCodeAttempts; i++)
        {
            await setUp.Visitor.SendAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions/confirm", new { subscriptionId = (string)other["subscriptionId"]!, code = "999999" });
        }

        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            Assert.Equal(StatusSubscriptions.MaxCodeAttempts, (await db.StatusSubscribers.SingleAsync(s => s.Id == Guid.Parse((string)other["subscriptionId"]!), Ct)).ConfirmationAttempts);
        }

        // Rate limits per client address and per number need Valkey, which these tests do not start (they fail open).
    }

    [Fact]
    public async Task Subscriptions_are_in_the_persons_copy_of_their_data_and_go_with_erasure()
    {
        using var setUp = await SetUpAsync("n4prv");
        var person = await database.CreateUserAsync(setUp.Tenant, BuiltInRoles.Requester);
        using var client = Factory.ForTenant(setUp.Tenant).As(person);
        await client.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { }, HttpStatusCode.Accepted);
        await using var scope = Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Zelvo.Data.Tenancy.ITenantContext>().SetTenant(setUp.Tenant.Id, setUp.Tenant.Slug);
        using var zip = new MemoryStream();
        await ActivatorUtilities.CreateInstance<Privacy.PersonalDataExport>(scope.ServiceProvider).WriteAsync(person.Id, zip, Ct);
        using (var archive = new ZipArchive(new MemoryStream(zip.ToArray())))
        {
            using var reader = new StreamReader(archive.GetEntry("personal-data.json")!.Open());
            var data = JsonNode.Parse(await reader.ReadToEndAsync(Ct))!;
            Assert.Equal(person.Email, (string?)data["statusSubscriptions"]![0]!["address"]);
        }

        var db = scope.ServiceProvider.GetRequiredService<Zelvo.Data.ZelvoDbContext>();
        var account = await db.Users.SingleAsync(u => u.Id == person.Id, Ct);
        await scope.ServiceProvider.GetRequiredService<Privacy.PersonalDataEraser>().ErasePersonAsync(account, "Asked", null, Ct);
        await using var check = TestData.AppContext(database, setUp.Tenant);
        Assert.False(await check.StatusSubscribers.AnyAsync(Ct));
    }

    [Fact]
    public async Task The_static_copy_is_published_when_the_page_changes_without_personal_data()
    {
        using var setUp = await SetUpAsync("n4snap");
        var subscriber = $"someone-{Guid.NewGuid():N}@example.test";
        await setUp.Visitor.SendOkAsync(HttpMethod.Post, "/api/v1/public/status/subscriptions", new { address = subscriber }, HttpStatusCode.Accepted);
        await StatusJobAsync(setUp);
        var (tenant, files) = _snapshots.Published.Last(p => p.Tenant == setUp.Tenant.Slug);
        Assert.Equal(["index.html", "en/index.html", "feed-en.atom", "ar/index.html", "feed-ar.atom", "status.json"], files.Select(f => f.Path));
        var arabic = System.Text.Encoding.UTF8.GetString(files.Single(f => f.Path == "ar/index.html").Content);
        Assert.Contains("dir=\"rtl\"", arabic, StringComparison.Ordinal);
        Assert.Contains("المدفوعات الإلكترونية", arabic, StringComparison.Ordinal);
        Assert.DoesNotContain(files, f => System.Text.Encoding.UTF8.GetString(f.Content).Contains(subscriber, StringComparison.Ordinal));
        // Without subscribe address set by the operator the copy does not link to the portal.
        Assert.DoesNotContain("#subscribe", arabic, StringComparison.Ordinal);

        // Unchanged, nothing is published again; a new notice is.
        var count = _snapshots.Published.Count(p => p.Tenant == setUp.Tenant.Slug);
        await StatusJobAsync(setUp);
        Assert.Equal(count, _snapshots.Published.Count(p => p.Tenant == setUp.Tenant.Slug));
        await NoticeAsync(setUp, setUp.Payments, "Payments <failing>");
        await StatusJobAsync(setUp);
        var latest = _snapshots.Published.Last(p => p.Tenant == setUp.Tenant.Slug).Files;
        var english = System.Text.Encoding.UTF8.GetString(latest.Single(f => f.Path == "en/index.html").Content);
        Assert.Contains("Payments &lt;failing&gt;", english, StringComparison.Ordinal);
        await using var db = TestData.AppContext(database, setUp.Tenant);
        var snapshot = await db.StatusSnapshots.SingleAsync(Ct);
        Assert.Null(snapshot.Error);
        Assert.NotNull(snapshot.PublishedAt);
    }

    [Fact]
    public async Task Open_alert_groups_suggest_a_status_for_the_services_they_reach()
    {
        using var setUp = await SetUpAsync("n4alrt");
        Guid groupId;
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var group = new AlertGroup { Title = "Disk full", Severity = AlertSeverity.Critical, State = AlertGroupState.Open, Outcome = AlertGroupOutcome.Incident, RootConfigurationItemId = setUp.Server };
            db.AlertGroups.Add(group);
            db.AlertGroups.Add(new AlertGroup { Title = "Noise", Severity = AlertSeverity.Critical, State = AlertGroupState.Open, Outcome = AlertGroupOutcome.Ignored, RootConfigurationItemId = setUp.Server });
            await db.SaveChangesAsync(Ct);
            groupId = group.Id;
        }

        var components = await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-page/refresh");
        _ = components;
        var list = await setUp.Admin.ArrayAsync("/api/v1/status-page/components");
        var payments = list.Single(c => (string?)c!["id"] == setUp.Payments.ToString())!;
        Assert.Equal(("PartialOutage", groupId.ToString()), ((string?)payments["suggestion"]!["status"], (string?)payments["suggestion"]!["alertGroupId"]));
        Assert.Null(list.Single(c => (string?)c!["id"] == setUp.Permits.ToString())!["suggestion"]);
    }

    [Fact]
    public async Task The_http_target_puts_each_file_with_its_token_and_refuses_addresses_the_policy_does_not_allow()
    {
        var handler = new RecordingHandler();
        var options = new StatusSnapshotOptions { Target = SnapshotTargetKind.Http, Url = "https://dmz.example.test/status/{tenant}", Token = Guid.NewGuid().ToString("N") };
        using var target = new HttpSnapshotTarget(options, handler);
        await target.PublishAsync("acme", [new SnapshotFile("en/index.html", "text/html; charset=utf-8", [1, 2]), new SnapshotFile("status.json", "application/json", [3])], Ct);
        Assert.Equal(["https://dmz.example.test/status/acme/en/index.html", "https://dmz.example.test/status/acme/status.json"], handler.Requests.Select(r => r.Uri));
        Assert.All(handler.Requests, r => Assert.Equal(("PUT", $"Bearer {options.Token}"), (r.Method, r.Authorization)));

        using var insecure = new HttpSnapshotTarget(new StatusSnapshotOptions { Target = SnapshotTargetKind.Http, Url = "http://dmz.example.test/" }, handler);
        await Assert.ThrowsAsync<Zelvo.Integrations.OutboundRequestBlockedException>(() => insecure.PublishAsync("acme", [], Ct));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string Method, string Uri, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }
    }

    [Fact]
    public void Snapshot_pages_encode_text_and_link_subscriptions_only_when_the_portal_is_reachable()
    {
        var summary = new PublicStatusResponse(ComponentStatus.Operational, DateTimeOffset.UtcNow, [], [], [], [], null, DateOnly.FromDateTime(DateTime.UtcNow), DateOnly.FromDateTime(DateTime.UtcNow),
            "Asia/Dubai", [SubscriptionChannel.Email]);
        var files = StatusSnapshotBuilder.Build(summary, new LocalizedText("<Acme>", "أكمي"), "ar", new Uri("https://status.example.test/ar/status"), new Uri("https://portal.example.test/"));
        var english = System.Text.Encoding.UTF8.GetString(files.Single(f => f.Path == "en/index.html").Content);
        Assert.Contains("&lt;Acme&gt;", english, StringComparison.Ordinal);
        Assert.Contains("https://portal.example.test/en/status#subscribe", english, StringComparison.Ordinal);
        Assert.Equal(files.Single(f => f.Path == "ar/index.html").Content, files.Single(f => f.Path == "index.html").Content);
    }
}
