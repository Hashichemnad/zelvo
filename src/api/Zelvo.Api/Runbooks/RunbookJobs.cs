using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Runbooks;

/// <summary>Wakes <see cref="RunbookJobs"/> when a run was started or a person decided.</summary>
internal sealed class RunbookSignal : IDisposable
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        try
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Already woken.
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _signal.Dispose();
}

/// <summary>
/// Runs runbooks in the background (task R1): woken at once by the API instance that started a run,
/// else every two seconds (<c>Runbooks:Jobs:Interval</c>), in tenants with runs that are due
/// (<c>zelvo_runbook_due_tenants()</c>). A run is leased by one instance at a time; several runs go
/// on side by side. Does nothing without module 29 in the license.
/// </summary>
internal sealed partial class RunbookJobs(IServiceScopeFactory scopes, RunbookSignal signal, IConfiguration configuration, ILogger<RunbookJobs> logger, TimeProvider time) : BackgroundService
{
    /// <summary>Runs one instance works on at a time.</summary>
    public const int MaxParallel = 8;

    /// <summary>Signals of one tenant looked at before the runs get their turn.</summary>
    public const int MaxSignals = 50;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Runbooks:Jobs:Enabled", true))
        {
            return;
        }

        var interval = configuration.GetValue("Runbooks:Jobs:Interval", TimeSpan.FromSeconds(2));
        var running = new List<Task>();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                running.RemoveAll(t => t.IsCompleted);
                await SignalsAsync(null, stoppingToken);
                while (running.Count < MaxParallel && await LeaseAsync(null, stoppingToken) is { } leased)
                {
                    running.Add(AdvanceAsync(leased, stoppingToken));
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await signal.WaitAsync(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// Works on every due run of <paramref name="tenant"/> until none is left; returns how many turns were
    /// made. For tests: they share one database, so each leaves the runs of other tests' tenants alone.
    /// </summary>
    public async Task<int> RunOnceAsync(Guid tenant, CancellationToken cancellationToken)
    {
        await SignalsAsync(tenant, cancellationToken);
        var turns = 0;
        while (turns < 1000 && await LeaseAsync(tenant, cancellationToken) is { } leased)
        {
            await AdvanceAsync(leased, cancellationToken);
            turns++;
        }

        return turns;
    }

    // Task R2: what happened since the last look may start runbooks. Leased for two minutes: whatever fails is looked at again.
    private async Task SignalsAsync(Guid? only, CancellationToken cancellationToken)
    {
        if (!scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.Runbooks))
        {
            return;
        }

        foreach (var (tenant, slug) in await TenantsAsync(only, cancellationToken))
        {
            for (var handled = 0; handled < MaxSignals; handled++)
            {
                await using var scope = Scope(tenant, slug);
                var now = time.GetUtcNow();
                var until = now.AddMinutes(2);
                var due = await scope.ServiceProvider.GetRequiredService<ZelvoDbContext>().Database.SqlQuery<Guid>($"""
                    UPDATE runbook_signals SET due_at = {until}, attempts = attempts + 1
                    WHERE id = (SELECT id FROM runbook_signals WHERE due_at <= {now} ORDER BY due_at LIMIT 1 FOR UPDATE SKIP LOCKED)
                    RETURNING id AS "Value"
                    """).ToListAsync(cancellationToken);
                if (due.Count == 0)
                {
                    break;
                }

                try
                {
                    await scope.ServiceProvider.GetRequiredService<RunbookAutomation>().HandleAsync(due[0], cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogSignalFailed(logger, due[0], exception);
                }
            }
        }
    }

    private async Task AdvanceAsync((Guid Tenant, string Slug, Guid Run) leased, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = Scope(leased.Tenant, leased.Slug);
            await scope.ServiceProvider.GetRequiredService<RunbookEngine>().AdvanceAsync(leased.Run, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRunFailed(logger, leased.Run, exception);
            try
            {
                // Looked at again a little later: a step that was running then ends as interrupted.
                await using var scope = Scope(leased.Tenant, leased.Slug);
                var later = time.GetUtcNow().AddSeconds(30);
                await scope.ServiceProvider.GetRequiredService<ZelvoDbContext>().RunbookRuns.Where(r => r.Id == leased.Run && r.FinishedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.LeaseUntil, (DateTimeOffset?)null).SetProperty(r => r.NextAttemptAt, later), cancellationToken);
            }
            catch (Exception second) when (second is not OperationCanceledException)
            {
                // The lease runs out by itself.
                LogRunFailed(logger, leased.Run, second);
            }
        }
        finally
        {
            signal.Wake();
        }
    }

    // The next due run of any tenant (or of one), leased.
    private async Task<(Guid Tenant, string Slug, Guid Run)?> LeaseAsync(Guid? only, CancellationToken cancellationToken)
    {
        if (!scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.Runbooks))
        {
            return null;
        }

        foreach (var (id, slug) in await TenantsAsync(only, cancellationToken))
        {
            await using var scope = Scope(id, slug);
            var now = time.GetUtcNow();
            var until = now + RunbookEngine.Lease;
            var run = await scope.ServiceProvider.GetRequiredService<ZelvoDbContext>().Database.SqlQuery<Guid>($"""
                UPDATE runbook_runs SET lease_until = {until}
                WHERE id = (SELECT id FROM runbook_runs
                            WHERE next_attempt_at IS NOT NULL AND next_attempt_at <= {now} AND (lease_until IS NULL OR lease_until < {now})
                            ORDER BY next_attempt_at LIMIT 1 FOR UPDATE SKIP LOCKED)
                RETURNING id AS "Value"
                """).ToListAsync(cancellationToken);
            if (run.Count > 0)
            {
                return (id, slug, run[0]);
            }
        }

        return null;
    }

    private AsyncServiceScope Scope(Guid tenantId, string slug)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "runbooks", "Runbooks");
        return scope;
    }

    private async Task<List<(Guid Id, string Slug)>> TenantsAsync(Guid? only, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_runbook_due_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            if (only is null || only == reader.GetGuid(0))
            {
                tenants.Add((reader.GetGuid(0), reader.GetString(1)));
            }
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The runbook job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Runbook signal {SignalId} could not be handled; it is looked at again shortly.")]
    private static partial void LogSignalFailed(ILogger logger, Guid signalId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Runbook run {RunId} could not go on; it is tried again shortly.")]
    private static partial void LogRunFailed(ILogger logger, Guid runId, Exception exception);
}
