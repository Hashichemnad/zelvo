using System.Net;
using Zelvo.Sdk.Generated.Models;

namespace Zelvo.Sdk.Tests;

/// <summary>
/// Task X2: the SDK against a running installation (CI: the test installation). Runs when
/// ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID are set (ZELVO_SDK_TENANT for a tenant
/// other than the default). The key's integration needs incidents.read and incidents.edit; the
/// incident is one the installation has (people raise incidents; integrations raise them through
/// the MCP server's create_incident tool).
/// </summary>
public sealed class ContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_changes_and_lists_incidents_and_refusals_are_typed()
    {
        var url = Environment.GetEnvironmentVariable("ZELVO_SDK_URL");
        var key = Environment.GetEnvironmentVariable("ZELVO_SDK_API_KEY");
        var incident = Guid.TryParse(Environment.GetEnvironmentVariable("ZELVO_SDK_INCIDENT_ID"), out var id) ? id : (Guid?)null;
        Assert.SkipWhen(string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key) || incident is null,
            "Set ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID to run against an installation.");
        using var client = ZelvoClient.Create(new ZelvoClientOptions { BaseUrl = new Uri(url!), ApiKey = key, Tenant = Environment.GetEnvironmentVariable("ZELVO_SDK_TENANT") });

        Assert.Equal("Zelvo", (await client.V1.System.Info.GetAsync(cancellationToken: Ct))?.Product);

        var etag = new ZelvoETag();
        var read = await client.V1.Incidents[incident!.Value].GetAsync(c => c.CaptureETag(etag), Ct);
        Assert.StartsWith("INC-", read!.Number, StringComparison.Ordinal);
        Assert.NotNull(etag.Value);
        var changed = await client.V1.Incidents[incident.Value].PatchAsync(new UpdateIncidentRequest { Title = $"SDK contract test (.NET) {DateTimeOffset.UtcNow:O}" }, c => c.IfMatch(etag), Ct);
        Assert.Equal(read.Number, changed!.Number);
        var stale = await Assert.ThrowsAsync<ZelvoApiException>(() =>
            client.V1.Incidents[incident.Value].PatchAsync(new UpdateIncidentRequest { Title = "Stale" }, c => c.IfMatch(etag), Ct));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.Status);
        Assert.Equal("version-mismatch", stale.Code);

        var missing = await Assert.ThrowsAsync<ZelvoApiException>(() => client.V1.Incidents[Guid.NewGuid()].GetAsync(cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        var people = await Assert.ThrowsAsync<ZelvoApiException>(() => client.V1.Incidents.PostAsync(new CreateIncidentRequest { Title = "Not for integrations" }, cancellationToken: Ct));
        Assert.Equal("people-only", people.Code);

        var seen = 0;
        await foreach (var _ in ZelvoPaging.AllAsync(
            (page, size, ct) => client.V1.Incidents.GetAsync(q => { q.QueryParameters.Page = page; q.QueryParameters.PageSize = size; }, ct),
            p => p.Items, p => p.TotalCount, pageSize: 1, Ct))
        {
            seen++;
        }

        Assert.True(seen >= 1);
    }
}
