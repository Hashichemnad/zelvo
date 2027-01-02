using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Zelvo.Data.Auditing;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Clients;

/// <summary>
/// Records the client each audit entry is about (task T1): <c>clientId</c> in its metadata, which
/// the hash chain covers. It is the record's own client, its ticket's, item's, chat's or person's,
/// else the client the caller is limited to or asked for (<c>?client=</c>). Entries about the organisation's own records have none.
/// </summary>
internal static class ClientAuditStamp
{
    private const string Key = "clientId";

    private const string Lookup = """
        SELECT id, client_id AS client_id FROM tickets WHERE id = ANY({0}) AND client_id IS NOT NULL
        UNION ALL SELECT id, client_id FROM configuration_items WHERE id = ANY({0}) AND client_id IS NOT NULL
        UNION ALL SELECT id, client_id FROM chat_sessions WHERE id = ANY({0}) AND client_id IS NOT NULL
        UNION ALL SELECT id, client_id FROM users WHERE id = ANY({0}) AND client_id IS NOT NULL
        """;

    private sealed record Found(Guid Id, Guid ClientId);

    /// <summary>Sets the client of <paramref name="events"/>; each comes with its record's entry, or none for entries written by hand.</summary>
    public static async Task ApplyAsync(
        ZelvoDbContext db, ITenantContext tenant, IReadOnlyList<(AuditEvent Event, EntityEntry? Record)> events, bool async, CancellationToken cancellationToken)
    {
        if (events.Count == 0)
        {
            return;
        }

        if (tenant.HasClients is null && tenant.Clients.Kind == ClientScopeKind.All)
        {
            tenant.HasClients = async ? await db.Clients.AnyAsync(cancellationToken).ConfigureAwait(false) : db.Clients.Any();
        }

        if (tenant.HasClients == false)
        {
            return;
        }

        var tracked = new Lazy<Dictionary<(Type, Guid), EntityEntry>>(() => Tracked(db));
        var unknown = new Dictionary<AuditEvent, HashSet<Guid>>();
        foreach (var (entry, record) in events)
        {
            var ids = new HashSet<Guid>();
            if ((record is null ? null : ClientOf(tracked, record, ids, 0)) is { } client)
            {
                Set(entry, client);
                continue;
            }

            if (Guid.TryParse(entry.EntityId, out var id))
            {
                ids.Add(id);
            }

            unknown[entry] = ids;
        }

        var wanted = unknown.Values.SelectMany(i => i).Distinct().ToArray();
        var found = new Dictionary<Guid, Guid>();
        if (wanted.Length > 0)
        {
            var query = db.Database.SqlQueryRaw<Found>(Lookup, wanted);
            foreach (var row in async ? await query.ToListAsync(cancellationToken).ConfigureAwait(false) : query.ToList())
            {
                found[row.Id] = row.ClientId;
            }
        }

        foreach (var (entry, ids) in unknown)
        {
            var client = ids.Select(i => found.TryGetValue(i, out var c) ? c : (Guid?)null).FirstOrDefault(c => c is not null) ?? tenant.Clients.OneClient ?? tenant.ClientFocus.ClientId;
            if (client is { } value)
            {
                Set(entry, value);
            }
        }
    }

    // The client of a tracked record: its own, else of the records it points at. Ids of records
    // that are not tracked are collected for the lookup.
    private static Guid? ClientOf(Lazy<Dictionary<(Type, Guid), EntityEntry>> tracked, EntityEntry record, HashSet<Guid> ids, int depth)
    {
        switch (record.Entity)
        {
            case ClientOrganisation client:
                return client.Id;
            case ClientAccess access:
                return access.ClientId;
            case IClientOwned { ClientId: { } own }:
                return own;
        }

        if (depth > 3)
        {
            return null;
        }

        foreach (var key in record.Metadata.GetForeignKeys().Where(k => k.Properties.Count == 1 && k.PrincipalEntityType.ClrType != typeof(Tenant)))
        {
            if (record.Property(key.Properties[0].Name).CurrentValue is not Guid id)
            {
                continue;
            }

            if (!tracked.Value.TryGetValue((key.PrincipalEntityType.ClrType, id), out var principal))
            {
                ids.Add(id);
            }
            else if (principal.Entity != record.Entity && ClientOf(tracked, principal, ids, depth + 1) is { } client)
            {
                return client;
            }
        }

        return null;
    }

    private static Dictionary<(Type, Guid), EntityEntry> Tracked(ZelvoDbContext db)
    {
        var entries = new Dictionary<(Type, Guid), EntityEntry>();
        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.Metadata.FindPrimaryKey() is { Properties: [var key] } && entry.Property(key.Name).CurrentValue is Guid id)
            {
                entries[(entry.Metadata.ClrType, id)] = entry;
            }
        }

        return entries;
    }

    private static void Set(AuditEvent entry, Guid client)
    {
        var metadata = entry.Metadata is { } text ? JsonNode.Parse(text)!.AsObject() : [];
        metadata[Key] = client.ToString("D");
        entry.Metadata = metadata.ToJsonString();
    }
}
