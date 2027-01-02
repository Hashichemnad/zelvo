using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Zelvo.Data.Catalog;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Knowledge;
using Zelvo.Data.Problems;
using Zelvo.Data.Search;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data.Clients;

/// <summary>A group or person was given a record of a client they do not serve (task T1); the API answers 422 <c>not-serving-client</c>.</summary>
public sealed class NotServingClientException : InvalidOperationException
{
    /// <summary>With Zelvo's message.</summary>
    public NotServingClientException()
        : base("The group or person does not serve this client.")
    {
    }

    /// <summary>With <paramref name="message"/>.</summary>
    public NotServingClientException(string message)
        : base(message)
    {
    }

    /// <summary>With <paramref name="message"/> and its cause.</summary>
    public NotServingClientException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Before every other interceptor: gives new records their client (task T1), so rules, webhooks and
/// notifications of the same save already know it. A ticket belongs to its requester's or
/// parent's client; everything else to the client the request names (<see cref="ITenantContext.NewRecordsClient"/>)
/// or is limited to. The database fills in the client of rows that hang on others.
/// </summary>
public sealed class ClientRecordInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        StampAsync(eventData.Context, async: false, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        await StampAsync(eventData.Context, async: true, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task StampAsync(DbContext? context, bool async, CancellationToken cancellationToken)
    {
        if (context is not ZelvoDbContext db || tenant.TenantId is null || tenant.HasClients == false)
        {
            return;
        }

        var added = db.ChangeTracker.Entries<IClientOwned>().Where(e => e.State == EntityState.Added && e.Entity.ClientId is null).Select(e => e.Entity).ToList();
        if (added.Count == 0)
        {
            return;
        }

        foreach (var record in added)
        {
            record.ClientId = record is Ticket ticket
                ? await OfTicketAsync(db, ticket, async, cancellationToken).ConfigureAwait(false)
                    ?? (ticket.Type is TicketType.Problem or TicketType.Change ? tenant.NewRecordsClient : null) ?? tenant.Clients.OneClient
                : tenant.NewRecordsClient ?? tenant.Clients.OneClient;
        }
    }

    /// <summary>The client a ticket that is not saved yet belongs to: its own, its requester's, else its parent's.</summary>
    public static async Task<Guid?> OfTicketAsync(ZelvoDbContext db, Ticket ticket, bool async, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ticket);
        if (ticket.ClientId is { } own)
        {
            return own;
        }

        var requester = ticket.Requester ?? db.ChangeTracker.Entries<Identity.UserAccount>().FirstOrDefault(e => e.Entity.Id == ticket.RequesterId)?.Entity;
        var query = db.Users.Where(u => u.Id == ticket.RequesterId).Select(u => u.ClientId);
        var client = requester is not null ? requester.ClientId
            : async ? await query.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) : query.FirstOrDefault();
        if (client is not null || ticket.ParentId is not { } parent)
        {
            return client;
        }

        var tracked = db.ChangeTracker.Entries<Ticket>().FirstOrDefault(e => e.Entity.Id == parent)?.Entity;
        var parents = db.Tickets.Where(t => t.Id == parent).Select(t => t.ClientId);
        return tracked is not null ? tracked.ClientId
            : async ? await parents.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) : parents.FirstOrDefault();
    }
}

/// <summary>What every save checks once all of its changes are known (task T1).</summary>
internal static class ClientSaveRules
{
    /// <summary>Refuses a client's ticket or task to a group or person who does not serve the client (approved plan: routing only to groups serving it).</summary>
    public static async Task CheckAssignmentsAsync(ZelvoDbContext db, ITenantContext tenant, bool async, CancellationToken cancellationToken)
    {
        if (tenant.HasClients == false)
        {
            return;
        }

        var given = new List<(Guid Client, Guid? Group, Guid? Person)>();
        foreach (var entry in db.ChangeTracker.Entries<Ticket>().Where(e => e.Entity.ClientId is not null))
        {
            Collect(given, entry, entry.Entity.ClientId!.Value, nameof(Ticket.GroupId), nameof(Ticket.AssigneeId));
        }

        foreach (var entry in db.ChangeTracker.Entries<RequestTask>().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var id = entry.Entity.TicketId;
            var ticket = db.ChangeTracker.Entries<Ticket>().FirstOrDefault(e => e.Entity.Id == id)?.Entity;
            var client = ticket is not null ? ticket.ClientId
                : async ? await db.Tickets.Where(t => t.Id == id).Select(t => t.ClientId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                : db.Tickets.Where(t => t.Id == id).Select(t => t.ClientId).FirstOrDefault();
            if (client is { } of)
            {
                Collect(given, entry, of, nameof(RequestTask.GroupId), nameof(RequestTask.AssigneeId));
            }
        }

        foreach (var client in given.GroupBy(g => g.Client))
        {
            var groups = client.Select(c => c.Group).OfType<Guid>().ToHashSet();
            if (groups.Count > 0)
            {
                var serving = db.ClientAccess.Where(a => a.ClientId == client.Key && a.GroupId != null && groups.Contains(a.GroupId.Value)).Select(a => a.GroupId!.Value);
                if (!groups.SetEquals(async ? await serving.ToListAsync(cancellationToken).ConfigureAwait(false) : serving.ToList()))
                {
                    throw new NotServingClientException();
                }
            }

            var people = client.Select(c => c.Person).OfType<Guid>().ToHashSet();
            if (people.Count > 0 && !people.SetEquals(await ClientAccessRules.WhoMaySeeAsync(tenant, db, client.Key, people, cancellationToken).ConfigureAwait(false)))
            {
                throw new NotServingClientException();
            }
        }
    }

    private static void Collect(List<(Guid, Guid?, Guid?)> given, EntityEntry entry, Guid client, string group, string person)
    {
        var added = entry.State == EntityState.Added;
        if (!added && entry.State != EntityState.Modified)
        {
            return;
        }

        var (g, p) = (entry.Property(group), entry.Property(person));
        var pair = (client, added || g.IsModified ? (Guid?)g.CurrentValue : null, added || p.IsModified ? (Guid?)p.CurrentValue : null);
        if (pair is not (_, null, null))
        {
            given.Add(pair);
        }
    }

    private sealed record Found(Guid Id, Guid? ClientId, Guid[]? OfferedTo);

    // Tickets, items and known errors are of one client; services and articles may be offered.
    private const string Lookup = """
        SELECT id, client_id AS client_id, NULL::uuid[] AS offered_to FROM tickets WHERE id = ANY({0}) AND client_id IS NOT NULL
        UNION ALL SELECT id, client_id, NULL::uuid[] FROM configuration_items WHERE id = ANY({0}) AND client_id IS NOT NULL
        UNION ALL SELECT e.id, t.client_id, NULL::uuid[] FROM known_errors e JOIN tickets t ON t.id = e.problem_id WHERE e.id = ANY({0}) AND t.client_id IS NOT NULL
        UNION ALL SELECT id, client_id, offered_to FROM kb_articles WHERE id = ANY({0}) AND (client_id IS NOT NULL OR offered_to IS NOT NULL)
        UNION ALL SELECT id, client_id, offered_to FROM catalog_services WHERE id = ANY({0}) AND (client_id IS NOT NULL OR offered_to IS NOT NULL)
        """;

    /// <summary>Writes into each new search document whose it is: <c>own</c>, a client's id, or <c>any</c> client (<see cref="ClientSearch"/>).</summary>
    public static async Task StampSearchAsync(ZelvoDbContext db, ITenantContext tenant, bool async, CancellationToken cancellationToken)
    {
        if (tenant.HasClients == false)
        {
            return;
        }

        var entries = db.ChangeTracker.Entries<SearchOutboxEntry>()
            .Where(e => e.State == EntityState.Added && e.Entity is { Operation: SearchOperation.Upsert, Document: not null })
            .Select(e => (Entry: e.Entity, Id: Guid.TryParse(e.Entity.DocumentId, out var id) ? id : Guid.Empty)).ToList();
        if (entries.Count == 0)
        {
            return;
        }

        var known = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var entry in db.ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case Ticket t: known[t.Id] = ClientSearch.Of(t.ClientId, null); break;
                case ConfigurationItem i: known[i.Id] = ClientSearch.Of(i.ClientId, null); break;
                case KbArticle a: known[a.Id] = ClientSearch.Of(a.ClientId, a.OfferedTo); break;
                case CatalogService s: known[s.Id] = ClientSearch.Of(s.ClientId, s.OfferedTo); break;
                case KnownError e when db.ChangeTracker.Entries<Ticket>().FirstOrDefault(t => t.Entity.Id == e.ProblemId)?.Entity is { } problem:
                    known[e.Id] = ClientSearch.Of(problem.ClientId, null);
                    break;
            }
        }

        var missing = entries.Select(e => e.Id).Where(i => !known.ContainsKey(i)).Distinct().ToArray();
        if (missing.Length > 0)
        {
            var query = db.Database.SqlQueryRaw<Found>(Lookup, missing);
            foreach (var row in async ? await query.ToListAsync(cancellationToken).ConfigureAwait(false) : query.ToList())
            {
                known[row.Id] = ClientSearch.Of(row.ClientId, row.OfferedTo);
            }
        }

        foreach (var (entry, id) in entries)
        {
            var document = JsonNode.Parse(entry.Document!)!.AsObject();
            document["clients"] = new JsonArray([.. known.GetValueOrDefault(id, ClientSearch.OwnOnly).Select(c => (JsonNode)c)]);
            entry.Document = document.ToJsonString();
        }
    }
}

/// <summary>Whose a search document is, as the index keeps it in <c>clients</c> (task T1).</summary>
public static class ClientSearch
{
    /// <summary>The organisation's own.</summary>
    public const string Own = "own";

    /// <summary>Offered to every client.</summary>
    public const string Any = "any";

    /// <summary>A document of the organisation that no client sees.</summary>
    public static IReadOnlyList<string> OwnOnly { get; } = [Own];

    /// <summary>The marks of a record.</summary>
    public static IReadOnlyList<string> Of(Guid? clientId, IReadOnlyCollection<Guid>? offeredTo) =>
        clientId is { } client ? [client.ToString("D")]
        : offeredTo is null ? OwnOnly
        : offeredTo.Count == 0 ? [Own, Any]
        : [Own, .. offeredTo.Select(c => c.ToString("D"))];

    /// <summary>The marks a caller limited to <paramref name="scope"/> may find; null when all.</summary>
    public static IReadOnlyList<string>? Findable(ClientScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var clients = scope.Clients.Select(c => c.ToString("D"));
        return scope.Kind switch
        {
            ClientScopeKind.All => null,
            ClientScopeKind.Only => scope.Clients.Count == 0 ? [] : [Any, .. clients],
            _ => [Own, .. clients],
        };
    }
}
