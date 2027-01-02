using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Clients;

/// <summary>
/// Who works for which client (task T1, decision 2 of the Phase 4 plan). Administrators
/// (<see cref="ClientPermissions.All"/>) see every client; staff the organisation's own records and
/// the clients they or their groups serve; a client's people only their client; integrations the
/// clients named on them. In a tenant without clients everyone sees everything, as before.
/// </summary>
public static class ClientAccessRules
{
    /// <summary>
    /// Permissions that show logs, credentials or settings of the whole tenant: with clients in the
    /// tenant they apply only together with <see cref="ClientPermissions.All"/>.
    /// </summary>
    public static IReadOnlySet<string> NeedAllClients { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "clients.manage", "audit.read", "integrations.manage", "ai.manage", "connectors.manage", "channels.manage", "scripts.manage",
        "payments.manage", "privacy.manage", "search.manage", "demo.reset", "runbooks.manage", "runbooks.approve",
    };

    /// <summary>Whether the tenant has clients. Answered once per scope.</summary>
    public static async Task<bool> HasClientsAsync(this ITenantContext tenant, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(db);
        if (tenant.HasClients is null)
        {
            await using var all = tenant.Clients.Kind == ClientScopeKind.All ? null
                : await tenant.UseClientsAsync(db, ClientScope.All, cancellationToken).ConfigureAwait(false);
            tenant.HasClients = await db.Clients.AnyAsync(cancellationToken).ConfigureAwait(false);
        }

        return tenant.HasClients.Value;
    }

    /// <summary>The clients of an integration in a tenant with clients.</summary>
    public static ClientScope ForIntegration(ClientAccessMode mode, IEnumerable<Guid> clients) => mode switch
    {
        ClientAccessMode.All => ClientScope.All,
        ClientAccessMode.Listed => ClientScope.Only(clients),
        _ => ClientScope.Own,
    };

    /// <summary>The clients a member of staff serves, directly or through their groups.</summary>
    public static async Task<ClientScope> ForStaffAsync(ZelvoDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var clients = await db.ClientAccess.AsNoTracking()
            .Where(a => a.UserId == userId || db.SupportGroupMembers.Any(m => m.GroupId == a.GroupId && m.UserId == userId))
            .Select(a => a.ClientId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        return ClientScope.Listed(clients);
    }

    /// <summary>
    /// The clients of the person a job works for (a scheduled report, an export, an approved
    /// action). Call it with a scope of every client, then set the result.
    /// </summary>
    public static async Task<ClientScope> ForPersonAsync(ITenantContext tenant, ZelvoDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        if (!await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false))
        {
            return ClientScope.All;
        }

        var person = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.ClientId, All = u.Roles.Any(r => r.Role!.Permissions.Any(p => p.Permission == ClientPermissions.All)) })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return person switch
        {
            null => ClientScope.Only(),
            { ClientId: { } client } => ClientScope.Only(client),
            { All: true } => ClientScope.All,
            _ => await ForStaffAsync(db, userId, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Limits a job's scope to the clients of the person it works for, so what it builds holds only
    /// what they may see.
    /// </summary>
    public static async Task ActForPersonAsync(ITenantContext tenant, ZelvoDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        tenant.SetClients(await ForPersonAsync(tenant, db, userId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Those of <paramref name="people"/> who may see a record of <paramref name="clientId"/> (null: the organisation's own).</summary>
    public static async Task<HashSet<Guid>> WhoMaySeeAsync(
        ITenantContext tenant, ZelvoDbContext db, Guid? clientId, IReadOnlyCollection<Guid> people, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(people);
        if (people.Count == 0 || !await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false))
        {
            return [.. people];
        }

        await using var all = await tenant.UseClientsAsync(db, ClientScope.All, cancellationToken).ConfigureAwait(false);
        var query = db.Users.AsNoTracking().Where(u => people.Contains(u.Id));
        query = clientId is { } client
            ? query.Where(u => u.ClientId == client || (u.ClientId == null
                && (u.Roles.Any(r => r.Role!.Permissions.Any(p => p.Permission == ClientPermissions.All))
                    || db.ClientAccess.Any(a => a.ClientId == client
                        && (a.UserId == u.Id || db.SupportGroupMembers.Any(m => m.GroupId == a.GroupId && m.UserId == u.Id))))))
            : query.Where(u => u.ClientId == null);
        return [.. await query.Select(u => u.Id).ToListAsync(cancellationToken).ConfigureAwait(false)];
    }

    /// <summary>
    /// The groups that may have tickets of <paramref name="clientId"/>: those serving the client, or
    /// for the organisation's own tickets (null) every group. Null when all may.
    /// </summary>
    public static async Task<HashSet<Guid>?> GroupsServingAsync(ZelvoDbContext db, Guid? clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return clientId is not { } client
            ? null
            : [.. await db.ClientAccess.AsNoTracking().Where(a => a.ClientId == client && a.GroupId != null).Select(a => a.GroupId!.Value)
                .ToListAsync(cancellationToken).ConfigureAwait(false)];
    }

    /// <summary>
    /// What is made from a client's records is the client's too: when every one of
    /// <paramref name="tickets"/> and <paramref name="items"/> belongs to the same client, and the request
    /// named none, new records of this request belong to it (a problem from its incidents, a change
    /// on its items, a maintenance window). Records of several clients make one of the organisation.
    /// </summary>
    public static async Task FollowAsync(
        ITenantContext tenant, ZelvoDbContext db, IReadOnlyCollection<Guid> tickets, IReadOnlyCollection<Guid> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(items);
        if (tenant.NewRecordsClient is not null || tickets.Count + items.Count == 0 || !await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var clients = await db.Tickets.AsNoTracking().Where(t => tickets.Contains(t.Id)).Select(t => t.ClientId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        clients.AddRange(await db.ConfigurationItems.AsNoTracking().Where(i => items.Contains(i.Id)).Select(i => i.ClientId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false));
        if (clients.Distinct().ToList() is [{ } only])
        {
            tenant.NewRecordsClient = only;
        }
    }

    /// <summary>
    /// Whether <paramref name="groupId"/> may take <paramref name="ticket"/>, which may not be saved
    /// yet. Used where Zelvo picks the group itself; a person's choice is refused at the save.
    /// </summary>
    public static async Task<bool> MayTakeAsync(ZelvoDbContext db, Tickets.Ticket ticket, Guid groupId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ticket.ClientId ??= await ClientRecordInterceptor.OfTicketAsync(db, ticket, async: true, cancellationToken).ConfigureAwait(false);
        return ticket.ClientId is null
            || (await GroupsServingAsync(db, ticket.ClientId, cancellationToken).ConfigureAwait(false))!.Contains(groupId);
    }

    /// <summary>The active client whose email domains include that of <paramref name="email"/>. Needs a scope of every client.</summary>
    public static async Task<Guid?> ForEmailAsync(ZelvoDbContext db, string? email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (email is null || email.LastIndexOf('@') is not (> 0 and var at))
        {
            return null;
        }

#pragma warning disable CA1308 // Domains are stored in lower case.
        var domain = email[(at + 1)..].Trim().ToLowerInvariant();
#pragma warning restore CA1308
        return await db.Clients.AsNoTracking().Where(c => c.Active && c.EmailDomains.Contains(domain)).OrderBy(c => c.Id).Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether <paramref name="subscription"/> works for a record of <paramref name="clientId"/>.</summary>
    public static bool Covers(this WebhookSubscription subscription, Guid? clientId)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return ForIntegration(subscription.ClientAccess, subscription.ClientIds).Includes(clientId);
    }
}
