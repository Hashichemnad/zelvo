using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Identity;

namespace Zelvo.Api.Tests;

/// <summary>
/// Screen recording (module 31, task S1; decisions 14 and 15): the recorder's options, Settings →
/// Recording and co-browse, recordings attached by the requester through the checked uploads, and
/// agents asking for one.
/// </summary>
public sealed class RecordingApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // A WebM file starts with the EBML header; the rest does not matter to the checks.
    private static MultipartFormDataContent Video(string name = "screen-recording.webm")
    {
        var content = new byte[64];
        new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }.CopyTo(content, 0);
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("video/webm");
        form.Add(file, "file", name);
        return form;
    }

    [Fact]
    public async Task The_requester_attaches_a_recording_within_the_tenants_limits_and_it_is_audited()
    {
        var tenant = await database.CreateTenantAsync("rec");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        using var visitor = _factory.ForTenant(tenant);
        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "The report page goes blank" }));

        // Decision 14: on by default, five minutes, the microphone allowed, within the attachment limit; open to visitors (the chat window).
        var options = await visitor.SendOkAsync(HttpMethod.Get, "/api/v1/recording");
        Assert.Equal((true, 300, true), ((bool)options["enabled"]!, (int)options["maxSeconds"]!, (bool)options["microphone"]!));
        Assert.Contains("webm", options["fileTypes"]!.AsArray().Select(t => (string?)t));
        Assert.True((long)options["maxBytes"]! > 0);

        var upload = await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=42", UriKind.Relative), Video(), Ct);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var attachment = (await upload.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
        Assert.Equal((42, "Pending"), ((int?)attachment["recordingSeconds"], (string?)attachment["scanStatus"]));
        var listed = Assert.Single((await agent.GetFromJsonAsync<JsonArray>(IncidentApi.Of(incident, "attachments"), Ct))!)!;
        Assert.Equal(42, (int?)listed["recordingSeconds"]);

        // Only the requester records (decision 15); a recording is a WebM or MP4 video no longer than the maximum.
        Assert.Equal("recording-requester-only", (await (await agent.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=10", UriKind.Relative), Video(), Ct)).ProblemAsync()).Code);
        Assert.Equal("recording-too-long", (await (await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=900", UriKind.Relative), Video(), Ct)).ProblemAsync()).Code);
        var pdf = new MultipartFormDataContent();
        pdf.Add(new ByteArrayContent("%PDF-1.7\n%%EOF"u8.ToArray()), "file", "notes.pdf");
        Assert.Equal("recording-type", (await (await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=10", UriKind.Relative), pdf, Ct)).ProblemAsync()).Code);

        // Settings → Recording and co-browse: settings.manage, checked, audited; turned off, recordings are refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Get, "/api/v1/settings/recording")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/v1/settings/recording", new { maxSeconds = 5 })).StatusCode);
        var saved = await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/recording", new { recordingEnabled = false, maxSeconds = 120, microphone = false });
        Assert.Equal((false, 120, false), ((bool)saved["recordingEnabled"]!, (int)saved["maxSeconds"]!, (bool)saved["microphone"]!));
        Assert.False((bool)(await visitor.SendOkAsync(HttpMethod.Get, "/api/v1/recording"))["enabled"]!);
        Assert.Equal("recording-off", (await (await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=10", UriKind.Relative), Video(), Ct)).ProblemAsync()).Code);

        // An ordinary video is still an ordinary attachment.
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(IncidentApi.Of(incident, "attachments"), Video("phone-video.webm"), Ct)).StatusCode);

        var audit = await database.AuditAsync(tenant);
        Assert.Contains(audit, e => e.Action == "tickets.attachment.recording-added" && e.Metadata!.Contains("recordingSeconds", StringComparison.Ordinal) && e.Metadata.Contains("42", StringComparison.Ordinal));
        Assert.Contains(audit, e => e.Action == "tickets.attachment.added");
    }

    [Fact]
    public async Task An_agent_asks_the_requester_for_a_recording_in_their_language()
    {
        var tenant = await database.CreateTenantAsync("recask");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var requesterUser = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(requesterUser);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        await using (var db = TestData.AppContext(database, tenant))
        {
            var account = await db.Users.SingleAsync(u => u.Id == requesterUser.Id, Ct);
            account.PreferredLanguage = "ar";
            await db.SaveChangesAsync(Ct);
        }

        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "لا تظهر الفاتورة" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/recording-requests")).StatusCode);

        var asked = await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/recording-requests", expected: HttpStatusCode.Created);
        Assert.Equal("ar", (string?)asked["language"]);
        Assert.EndsWith($"/ar/my-incidents/{incident}?record=1#record", (string)asked["link"]!, StringComparison.Ordinal);

        // The requester sees it as a public reply with the link (and is notified as for any reply).
        var comments = await requester.GetFromJsonAsync<JsonArray>(IncidentApi.Of(incident, "comments"), Ct);
        var reply = Assert.Single(comments!)!;
        Assert.Equal(("Public", "ar", true), ((string?)reply["visibility"], (string?)reply["language"], (bool)reply["byStaff"]!));
        Assert.Contains("«تسجيل شاشتي»", (string)reply["body"]!, StringComparison.Ordinal);
        Assert.Contains((string)asked["link"]!, (string)reply["body"]!, StringComparison.Ordinal);
        Assert.Contains(await database.AuditAsync(tenant), e => e.Action == "recording.requested");

        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/recording", new { recordingEnabled = false });
        Assert.Equal("recording-off", (await (await agent.SendAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/recording-requests")).ProblemAsync()).Code);
    }
}
