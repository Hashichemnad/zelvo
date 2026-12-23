using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Zelvo.Data.Clients;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Auditing;

/// <summary>
/// Before every save: fills in the tenant of new tenant-owned rows, refuses rows of another
/// tenant, and adds an audit entry for each created, changed or deleted
/// <see cref="IAuditedEntity"/>. The entries are saved in the same transaction as the change.
/// </summary>
public sealed class AuditSaveChangesInterceptor(ITenantContext tenantContext, IAuditContext auditContext)
    : SaveChangesInterceptor
{
    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        PrepareAsync(eventData.Context, async: false, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await PrepareAsync(eventData.Context, async: true, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task PrepareAsync(DbContext? context, bool async, CancellationToken cancellationToken)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();
        StampTenant(context);
        var changes = AuditChangeCollector.Collect(context, tenantContext, auditContext);
        if (context is ZelvoDbContext db)
        {
            await ClientSaveRules.CheckAssignmentsAsync(db, tenantContext, async, cancellationToken).ConfigureAwait(false);
            await ClientSaveRules.StampSearchAsync(db, tenantContext, async, cancellationToken).ConfigureAwait(false);

            // Task T1: every entry records the client it is about.
            var written = db.ChangeTracker.Entries<AuditEvent>().Where(e => e.State == EntityState.Added)
                .Select(e => (e.Entity, (EntityEntry?)null)).ToList();
            await ClientAuditStamp.ApplyAsync(db, tenantContext, [.. changes.Select(c => (c.Event, (EntityEntry?)c.Record)), .. written], async, cancellationToken)
                .ConfigureAwait(false);
        }

        context.Set<AuditEvent>().AddRange(changes.Select(c => c.Event));
    }

    private void StampTenant(DbContext context)
    {
        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                entry.Entity.TenantId = tenantContext.TenantId
                    ?? throw new InvalidOperationException("A tenant-owned record needs a tenant, but none is set.");
            }
            else if (entry.State is EntityState.Added or EntityState.Modified
                     && entry.Entity.TenantId != tenantContext.TenantId)
            {
                // Row-level security refuses this too; failing here gives a clearer error.
                throw new InvalidOperationException("A record of another tenant cannot be written.");
            }
        }
    }
}
