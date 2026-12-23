using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Clients;

/// <summary>Limits what jobs and Zelvo's own analysis look at to the client they work for (task T1).</summary>
public static class ClientWork
{
    /// <summary>
    /// Runs <paramref name="work"/> once for the organisation's own records and once per active
    /// client the caller serves, each time seeing only that partition, so an analysis never groups
    /// records of two clients. In a tenant without clients it runs once, as before.
    /// </summary>
    public static async Task ForEachPartitionAsync(ITenantContext? tenant, ZelvoDbContext db, Func<Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        if (tenant is null || !await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false))
        {
            await work().ConfigureAwait(false);
            return;
        }

        var scope = tenant.Clients;
        var clients = await db.Clients.AsNoTracking().Where(c => c.Active).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var partitions = clients.Where(c => scope.Includes(c)).Select(c => ClientScope.Only(c));
        foreach (var partition in scope.Includes(null) ? partitions.Prepend(ClientScope.Own) : partitions)
        {
            await using (await tenant.UseClientsAsync(db, partition, cancellationToken).ConfigureAwait(false))
            {
                await work().ConfigureAwait(false);
            }

            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// The scope to handle <paramref name="ticket"/> in: the organisation's own records and its client's,
    /// never another client's, whoever asks. Dispose it to go back.
    /// </summary>
    public static async Task<IAsyncDisposable?> UseTicketAsync(ITenantContext? tenant, ZelvoDbContext db, Guid? ticketClient, CancellationToken cancellationToken) =>
        tenant is null || !await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false) ? null
            : await tenant.UseClientsAsync(db, ticketClient is { } client ? ClientScope.Listed([client]) : ClientScope.Own, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The scope of a source that reports for one client (monitoring, discovery): that client only. A
    /// source of the organisation reports for everyone, so it looks in every client. Dispose it to go back.
    /// </summary>
    public static async Task<IAsyncDisposable?> UseSourceAsync(ITenantContext? tenant, ZelvoDbContext db, Guid? sourceClient, CancellationToken cancellationToken) =>
        tenant is null || !await tenant.HasClientsAsync(db, cancellationToken).ConfigureAwait(false) ? null
            : await tenant.UseClientsAsync(db, sourceClient is { } client ? ClientScope.Only(client) : ClientScope.All, cancellationToken).ConfigureAwait(false);
}
