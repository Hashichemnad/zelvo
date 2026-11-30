using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Zelvo.Sdk.Generated.Models;

namespace Zelvo.Sdk.Tests;

/// <summary>A server in memory: answers each request with the next queued answer and keeps what it got.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public Queue<Func<HttpRequestMessage, HttpResponseMessage>> Answers { get; } = new();

    public List<(HttpRequestMessage Request, string? Body)> Received { get; } = [];

    public FakeServer Answer(HttpStatusCode status, string json, Action<HttpResponseMessage>? headers = null, string type = "application/json")
    {
        Answers.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, type) };
            headers?.Invoke(response);
            return response;
        });
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Received.Add((request, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
        return Answers.Count == 0 ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : Answers.Dequeue()(request);
    }
}

public sealed class SdkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (ZelvoClient Client, FakeServer Server) Client(string? key = null, ZelvoClientCredentials? oauth = null, string? tenant = "acme")
    {
        var server = new FakeServer();
        var client = ZelvoClient.Create(new ZelvoClientOptions
        {
            BaseUrl = new Uri("https://zelvo.example"),
            ApiKey = oauth is null ? key ?? "zvk_" + Guid.NewGuid().ToString("N") : null,
            ClientCredentials = oauth,
            Tenant = tenant,
            InnerHandler = server,
            MaxRetryDelay = TimeSpan.FromMilliseconds(10),
        });
        return (client, server);
    }

    private const string Page = """{"items":[{"id":"0191e9f4-0000-7000-8000-000000000001","number":"INC-000001","title":"Printer jam"}],"page":1,"pageSize":25,"totalCount":1}""";

    [Fact]
    public async Task Requests_carry_the_key_and_the_tenant_and_answers_are_typed()
    {
        var key = "zvk_" + Guid.NewGuid().ToString("N");
        var (client, server) = Client(key);
        using var _ = client;
        server.Answer(HttpStatusCode.OK, Page);
        var page = await client.V1.Incidents.GetAsync(r => { r.QueryParameters.Page = 1; r.QueryParameters.PageSize = 25; }, Ct);
        Assert.Equal("INC-000001", Assert.Single(page!.Items!).Number);
        var (request, _) = Assert.Single(server.Received);
        Assert.Equal(key, request.Headers.GetValues("X-Api-Key").Single());
        Assert.Equal("acme", request.Headers.GetValues("X-Zelvo-Tenant").Single());
        Assert.Equal("https://zelvo.example/api/v1/incidents?Page=1&PageSize=25", request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Problem_details_become_typed_errors_with_their_code()
    {
        var (client, server) = Client();
        using var _ = client;
        server.Answer(HttpStatusCode.BadRequest, """{"type":"urn:zelvo:problem:validation-failed","title":"One or more validation errors occurred.","status":400,"code":"validation-failed","errors":{"title":["Give a title."]}}""",
            type: "application/problem+json");
        var error = await Assert.ThrowsAsync<ZelvoApiException>(() => client.V1.Incidents.PostAsync(new CreateIncidentRequest(), cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.BadRequest, error.Status);
        Assert.Equal("validation-failed", error.Code);
        Assert.Equal(["Give a title."], error.Errors["title"]);
    }

    [Fact]
    public async Task Rate_limited_requests_are_sent_again_after_the_wait_the_api_names()
    {
        var (client, server) = Client();
        using var _ = client;
        server.Answer((HttpStatusCode)429, """{"code":"rate-limited","title":"Too many requests."}""", r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero))
            .Answer((HttpStatusCode)429, """{"code":"rate-limited"}""", r => r.Headers.Add("RateLimit-Reset", "0"))
            .Answer(HttpStatusCode.Created, """{"id":"0191e9f4-0000-7000-8000-000000000002","number":"INC-000002","title":"Laptop"}""");
        var created = await client.V1.Incidents.PostAsync(new CreateIncidentRequest { Title = "Laptop" }, cancellationToken: Ct);
        Assert.Equal("INC-000002", created!.Number);
        Assert.Equal(3, server.Received.Count);
        Assert.All(server.Received, r => Assert.Contains("\"title\":\"Laptop\"", r.Body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Retries_stop_after_the_limit_with_the_refusal()
    {
        var (client, server) = Client();
        using var _ = client;
        for (var i = 0; i < 4; i++)
        {
            server.Answer((HttpStatusCode)429, """{"code":"rate-limited"}""");
        }

        var error = await Assert.ThrowsAsync<ZelvoApiException>(() => client.V1.Incidents.GetAsync(cancellationToken: Ct));
        Assert.Equal("rate-limited", error.Code);
        Assert.Equal(4, server.Received.Count);
    }

    [Fact]
    public async Task Client_credentials_are_exchanged_kept_and_refreshed_after_a_401()
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var (client, server) = Client(oauth: new ZelvoClientCredentials(new Uri("https://zelvo.example/auth/realms/zelvo-acme/protocol/openid-connect/token"), "zelvo-int-x", secret));
        using var _ = client;
        var first = Guid.NewGuid().ToString("N");
        var second = Guid.NewGuid().ToString("N");
        server.Answer(HttpStatusCode.OK, $$"""{"access_token":"{{first}}","expires_in":300}""")
            .Answer(HttpStatusCode.OK, Page)
            .Answer(HttpStatusCode.OK, Page)
            .Answer(HttpStatusCode.Unauthorized, """{"code":"unauthorized"}""")
            .Answer(HttpStatusCode.OK, $$"""{"access_token":"{{second}}","expires_in":300}""")
            .Answer(HttpStatusCode.OK, Page);
        await client.V1.Incidents.GetAsync(cancellationToken: Ct);
        await client.V1.Incidents.GetAsync(cancellationToken: Ct);
        await client.V1.Incidents.GetAsync(cancellationToken: Ct);
        Assert.Contains("grant_type=client_credentials", server.Received[0].Body, StringComparison.Ordinal);
        Assert.Equal($"Bearer {first}", server.Received[1].Request.Headers.Authorization!.ToString());
        Assert.Equal($"Bearer {first}", server.Received[2].Request.Headers.Authorization!.ToString());
        Assert.Equal($"Bearer {second}", server.Received[5].Request.Headers.Authorization!.ToString());
        Assert.False(server.Received[1].Request.Headers.Contains("X-Api-Key"));
    }

    [Fact]
    public async Task ETags_are_read_and_sent_back_as_if_match()
    {
        var (client, server) = Client();
        using var _ = client;
        var id = Guid.Parse("0191e9f4-0000-7000-8000-000000000003");
        server.Answer(HttpStatusCode.OK, """{"id":"0191e9f4-0000-7000-8000-000000000003","number":"INC-000003"}""", r => r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"42\""))
            .Answer(HttpStatusCode.PreconditionFailed, """{"code":"version-mismatch","title":"Changed by someone else."}""");
        var etag = new ZelvoETag();
        await client.V1.Incidents[id].GetAsync(r => r.CaptureETag(etag), Ct);
        Assert.Equal("\"42\"", etag.Value);
        var error = await Assert.ThrowsAsync<ZelvoApiException>(() => client.V1.Incidents[id].PatchAsync(new UpdateIncidentRequest { Title = "New" }, r => r.IfMatch(etag), Ct));
        Assert.True(error.IsVersionMismatch);
        Assert.Equal("\"42\"", server.Received[1].Request.Headers.GetValues("If-Match").Single());
    }

    [Fact]
    public async Task Paging_reads_every_page()
    {
        var pages = new Dictionary<int, (string[] Items, long Total)> { [1] = (["a", "b"], 5), [2] = (["c", "d"], 5), [3] = (["e"], 5) };
        var seen = new List<string>();
        await foreach (var item in ZelvoPaging.AllAsync((page, size, _) => Task.FromResult<Box?>(new Box(pages[page].Items, pages[page].Total)), p => p.Items, p => p.Total, pageSize: 2, Ct))
        {
            seen.Add(item);
        }

        Assert.Equal(["a", "b", "c", "d", "e"], seen);
    }

    private sealed record Box(string[] Items, long Total);

    [Fact]
    public void Webhook_signatures_are_checked_like_standard_webhooks()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var secret = "whsec_" + Convert.ToBase64String(key);
        var id = "msg_" + Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body = """{"type":"ticket.created","data":{"number":"INC-000001"}}""";
        var signature = "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}")));
        var other = "v1," + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        Assert.True(ZelvoWebhooks.Verify(secret, id, timestamp, signature, body));
        Assert.True(ZelvoWebhooks.Verify(secret, id, timestamp, $"{other} {signature}", body));
        Assert.False(ZelvoWebhooks.Verify(secret, id, timestamp, signature, body + " "));
        Assert.False(ZelvoWebhooks.Verify(secret, id, timestamp, other, body));
        Assert.False(ZelvoWebhooks.Verify(secret, id, timestamp, signature, body, now: now.AddMinutes(6)));
        Assert.False(ZelvoWebhooks.Verify("not-a-secret", id, timestamp, signature, body));
        var headers = new Dictionary<string, string> { ["webhook-id"] = id, ["webhook-timestamp"] = timestamp, ["webhook-signature"] = signature };
        Assert.True(ZelvoWebhooks.Verify(secret, h => headers.GetValueOrDefault(h), body));
    }

    [Fact]
    public async Task The_mcp_client_lists_and_calls_tools_from_json_or_server_sent_events()
    {
        var (client, server) = Client();
        using var _ = client;
        server.Answer(HttpStatusCode.OK, """{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"search_knowledge"}]}}""")
            .Answer(HttpStatusCode.OK, "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}]}}\n\n", type: "text/event-stream");
        var tools = await client.Mcp.ListToolsAsync(Ct);
        Assert.Equal("search_knowledge", (string)tools[0]!["name"]!);
        var result = await client.Mcp.CallToolAsync("search_knowledge", new() { ["query"] = "printer" }, Ct);
        Assert.Equal("ok", (string)result["content"]![0]!["text"]!);
        Assert.Equal("https://zelvo.example/api/v1/mcp", server.Received[1].Request.RequestUri!.AbsoluteUri);
        Assert.Contains("\"method\":\"tools/call\"", server.Received[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_client_needs_a_key_or_client_credentials()
    {
        Assert.Throws<ArgumentException>(() => ZelvoClient.Create(new ZelvoClientOptions { BaseUrl = new Uri("https://zelvo.example") }));
    }
}
