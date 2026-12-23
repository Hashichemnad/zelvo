using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Zelvo.Data;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Workflows.Rules;

/// <summary>
/// Task R2: a new incident is looked at by the runbook job when a runbook has triggers, whoever
/// raised it (API or worker). Child incidents are left out (their parent was looked at) and so are
/// those event rules raise: their alert group is looked at instead.
/// </summary>
public sealed class RunbookSignalInterceptor(ITenantContext tenantContext) : SaveChangesInterceptor, IZelvoSaveChangesInterceptor
{
    /// <summary>Time for the request that raised it to link its configuration items.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        AddAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        await AddAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task AddAsync(DbContext? context, CancellationToken cancellationToken)
    {
        if (context is not ZelvoDbContext db || tenantContext.TenantId is not { } tenant)
        {
            return;
        }

        var raised = db.ChangeTracker.Entries<Ticket>().Where(e => e.State == EntityState.Added && e.Entity.Type == TicketType.Incident
            && e.Entity.ParentId is null && e.Entity.Channel != TicketChannel.Monitoring && TicketWorkflowStates.Contains(e.Entity.State)).Select(e => e.Entity.Id).ToList();
        if (raised.Count == 0 || !await db.Runbooks.AnyAsync(r => r.Active && r.HasTriggers && r.AutomaticPausedAt == null, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        db.RunbookSignals.AddRange(raised.Select(id => new RunbookSignalEntry { TenantId = tenant, Kind = RunbookSignalKind.Incident, TicketId = id, CreatedAt = now, DueAt = now + Delay }));
    }

    // Imported incidents that are already over start nothing.
    private static readonly TicketState[] TicketWorkflowStates = [TicketState.New, TicketState.Assigned, TicketState.InProgress];
}
