using System.Net;
using Zelvo.Data.Identity;

namespace Zelvo.Api.Tests;

/// <summary>
/// The ticket core's list order (UI redesign task U2: sortable column headers sort the whole list
/// on the server), against PostgreSQL.
/// </summary>
public sealed class TicketSortApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Staff_lists_sort_by_number_title_and_dates_both_ways_and_refuse_other_values()
    {
        var tenant = await database.CreateTenantAsync("srt");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);
        var agentUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        using var agent = _factory.ForTenant(tenant).As(agentUser);

        var banana = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Banana printer" }));
        var apple = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Apple laptop" }));
        var cherry = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Cherry phone" }));

        async Task<string[]> Titles(string path) =>
            [.. (await admin.SendOkAsync(HttpMethod.Get, path))["items"]!.AsArray().Select(i => (string)i!["title"]!)];

        // Newest first without a sort, as before.
        Assert.Equal(["Cherry phone", "Apple laptop", "Banana printer"], await Titles("/api/v1/incidents"));
        Assert.Equal(["Apple laptop", "Banana printer", "Cherry phone"], await Titles("/api/v1/incidents?sort=title"));
        Assert.Equal(["Cherry phone", "Banana printer", "Apple laptop"], await Titles("/api/v1/incidents?sort=-title"));
        Assert.Equal(["Banana printer", "Apple laptop", "Cherry phone"], await Titles("/api/v1/incidents?sort=number"));
        Assert.Equal(["Cherry phone", "Apple laptop", "Banana printer"], await Titles("/api/v1/incidents?sort=-number"));
        Assert.Equal(["Banana printer", "Apple laptop", "Cherry phone"], await Titles("/api/v1/incidents?sort=created"));

        // The last one changed comes first with -updated.
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{banana}/assignment", new { assigneeId = agentUser.Id });
        Assert.Equal("Banana printer", (await Titles("/api/v1/incidents?sort=-updated"))[0]);
        Assert.Equal("Banana printer", (await Titles("/api/v1/incidents?sort=updated"))[^1]);

        // Pages of a sorted list never overlap.
        var first = await Titles("/api/v1/incidents?sort=title&pageSize=2");
        var second = await Titles("/api/v1/incidents?sort=title&pageSize=2&page=2");
        Assert.Equal(["Apple laptop", "Banana printer", "Cherry phone"], [.. first, .. second]);

        // Other ticket-core lists take the same values.
        await agent.SendOkAsync(HttpMethod.Post, "/api/v1/problems", new { title = "Zebra crossing lights", incidentIds = new[] { apple } }, HttpStatusCode.Created);
        await agent.SendOkAsync(HttpMethod.Post, "/api/v1/problems", new { title = "Antenna faults", incidentIds = new[] { cherry } }, HttpStatusCode.Created);
        var problems = (await admin.SendOkAsync(HttpMethod.Get, "/api/v1/problems?sort=title"))["items"]!.AsArray().Select(p => (string)p!["title"]!).ToArray();
        Assert.Equal(["Antenna faults", "Zebra crossing lights"], problems);

        // Anything else is refused, not silently ignored.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Get, "/api/v1/incidents?sort=requester")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Get, "/api/v1/problems?sort=-priority")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Get, "/api/v1/service-requests?sort=title;drop")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Get, "/api/v1/customer-voice?sort=state")).StatusCode);
    }
}
