using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Auditing;

/// <summary>Result of checking a tenant's audit hash chain.</summary>
public sealed class AuditChainVerification
{
    /// <summary>Entries checked and found intact, from the start of the chain.</summary>
    public long EventsChecked { get; init; }

    /// <summary>First entry that was changed, removed or reordered; <see langword="null"/> when the chain is intact.</summary>
    public long? FirstInvalidSequence { get; init; }

    /// <summary>Sequence of the newest entry.</summary>
    public long? HeadSequence { get; init; }

    /// <summary>Hash of the newest entry. Recording it elsewhere lets a later check detect removed newest entries.</summary>
    public byte[]? HeadHash { get; init; }

    /// <summary>The chain is intact.</summary>
    public bool IsValid => FirstInvalidSequence is null;
}

/// <summary>Audit hash chain checks.</summary>
public static class AuditChain
{
    /// <summary>
    /// Recomputes every hash of the tenant's chain in the database. Row-level security applies,
    /// so the application can only check the current tenant.
    /// </summary>
    public static async Task<AuditChainVerification> VerifyAuditChainAsync(
        this ZelvoDbContext db, Guid tenantId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        // Column names follow the snake_case naming convention, also for raw SQL results.
        var results = await db.Database.SqlQuery<AuditChainVerification>($"""
            SELECT events_checked, first_invalid_sequence, head_sequence, head_hash
            FROM zelvo_verify_audit_chain({tenantId})
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        return results.Single();
    }

    /// <summary>
    /// <see cref="VerifyAuditChainAsync"/> over every entry of the tenant, whichever clients the
    /// caller serves or has chosen (module 30): a chain with the entries of other clients left out
    /// would look broken. The result says nothing about any one entry's content.
    /// </summary>
    public static Task<AuditChainVerification> VerifyWholeAuditChainAsync(this ZelvoDbContext db, Guid tenantId, CancellationToken cancellationToken = default) =>
        db.ForWholeTenantAsync(() => db.VerifyAuditChainAsync(tenantId, cancellationToken), cancellationToken);

    /// <summary>
    /// Runs <paramref name="read"/> with every client of the tenant in view, in a transaction that is
    /// rolled back, so the connection returns to the caller's own clients whatever happens. For
    /// reads whose answer holds no client's data.
    /// </summary>
    public static async Task<T> ForWholeTenantAsync<T>(this ZelvoDbContext db, Func<Task<T>> read, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(read);
        const string savepoint = "whole_tenant";
        var outer = db.Database.CurrentTransaction;
        await using var own = outer is null ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) : null;
        if (outer is not null)
        {
            await outer.CreateSavepointAsync(savepoint, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT set_config({TenantConnectionInterceptor.ClientScopeSetting}, {ClientScope.All.Setting}, true), set_config({TenantConnectionInterceptor.ClientFocusSetting}, {ClientFocus.None.Setting}, true)",
                cancellationToken).ConfigureAwait(false);
            return await read().ConfigureAwait(false);
        }
        finally
        {
            if (outer is not null)
            {
                await outer.RollbackToSavepointAsync(savepoint, CancellationToken.None).ConfigureAwait(false);
            }
            else if (own is not null)
            {
                await own.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
