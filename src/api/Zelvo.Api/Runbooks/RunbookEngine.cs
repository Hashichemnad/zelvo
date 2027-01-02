using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Api.Catalog;
using Zelvo.Api.Changes;
using Zelvo.Api.Settings;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Changes;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tickets;
using Zelvo.Integrations;
using Zelvo.Notifications;
using Zelvo.Scripts;
using Zelvo.Search;
using Zelvo.Secrets;
using Zelvo.Tickets;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// Carries out the steps of one run (module 29, task R1) for <see cref="RunbookJobs"/>: every step's
/// request and answer is saved as it happens, so the run is followed live and survives a restart.
/// A step that was running when the API stopped fails as <c>interrupted</c> and is never sent twice.
/// When a step fails, the rollback steps of those before it run in reverse order. A dry run uses
/// the same path but sends nothing: scripts run as X1 dry runs, the other steps show their request.
/// </summary>
internal sealed class RunbookEngine(
    ZelvoDbContext db, AuditContext actor, IAuditLog audit, ScriptExecutor scripts, RestRunner rest, ISecretProtector secrets, IAiToolRunner tools, ISearchIndexer indexer,
    TenantSettingsStore settings, RunbookAutomation automation, TimeProvider time)
{
    /// <summary>How long one job instance keeps a run: longer than the longest step made in one go.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    /// <summary>How often a finished run looks whether its alerts cleared.</summary>
    public static readonly TimeSpan VerifyEvery = TimeSpan.FromSeconds(10);

    private enum Ending
    {
        Done,
        Failed,
        Wait,
        Person,
    }

    private sealed record StepResult(Ending Ending, Dictionary<string, string?>? Output = null, string? Code = null, string? Message = null, DateTimeOffset? Until = null)
    {
        public static StepResult Fail(string code, string message, Dictionary<string, string?>? output = null) => new(Ending.Failed, output, code, message);
    }

    private RunbookRun _run = null!;
    private Runbook _runbook = null!;
    private RunbookVersion _version = null!;
    private RunbookParts _parts = null!;
    private Dictionary<string, RunbookStep> _steps = null!;
    private Dictionary<string, string?> _values = null!;
    private Ticket? _ticket;

    /// <summary>Goes on with run <paramref name="id"/> until it ends or has to wait.</summary>
    public async Task AdvanceAsync(Guid id, CancellationToken cancellationToken)
    {
        var run = await db.RunbookRuns.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null || RunbookRun.IsOver(run.Status))
        {
            return;
        }

        _run = run;
        _runbook = await db.Runbooks.AsNoTracking().SingleAsync(r => r.Id == run.RunbookId, cancellationToken);
        _version = await db.RunbookVersions.AsNoTracking().SingleAsync(v => v.Id == run.VersionId, cancellationToken);
        var steps = RunbookDocuments.ReadSteps(_version.Steps);
        _steps = steps.ToDictionary(s => s.Key, StringComparer.Ordinal);
        _parts = await RunbookParts.LoadAsync(db, steps, cancellationToken);
        _values = RunbookDocuments.ReadValues(run.Working);
        _ticket = run.TicketId is { } ticketId ? await db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken) : null;
        await ActAsRequesterAsync(cancellationToken);
        var rows = await db.RunbookRunSteps.Where(s => s.RunId == id).ToListAsync(cancellationToken);
        if (run.Status == RunbookRunStatus.WaitingApproval)
        {
            await EndWaitingAsync(rows, cancellationToken);
            return;
        }

        if (run.Status == RunbookRunStatus.Verifying && run.StopRequestedById is null)
        {
            await VerifyAsync(rows, cancellationToken);
            return;
        }

        // The kill switch also holds what was started a moment before it.
        if (run.StartedAt is null && _version.Risk == RunbookRisk.Low && RunbookRun.IsAutomatic(run.Trigger)
            && (await settings.GetAsync(RunbookSettings.Settings, cancellationToken)).PauseAll)
        {
            run.Code = "automation-paused";
            Skip(rows);
            await EndAsync(RunbookRunStatus.Stopped, rows, cancellationToken);
            return;
        }

        if (run.StartedAt is null)
        {
            run.StartedAt = time.GetUtcNow();
            run.Status = RunbookRunStatus.Running;
            await db.SaveChangesAsync(cancellationToken);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await db.RunbookRuns.AsNoTracking().Where(r => r.Id == id).Select(r => r.StopRequestedById).SingleAsync(cancellationToken) is not null)
            {
                Skip(rows);
                await EndAsync(RunbookRunStatus.Stopped, rows, cancellationToken);
                return;
            }

            await PrepareRollbackAsync(rows, cancellationToken);
            if (rows.Where(IsOpen).OrderBy(r => r.Phase).ThenBy(r => r.Position).FirstOrDefault() is not { } row)
            {
                var outcome = Outcome(rows);
                if (outcome == RunbookRunStatus.Succeeded && await StartVerifyingAsync(cancellationToken))
                {
                    return;
                }

                await EndAsync(outcome, rows, cancellationToken);
                return;
            }

            run.LeaseUntil = time.GetUtcNow() + Lease;
            var step = row.Phase == RunbookPhase.Rollback ? _steps[row.StepKey].Rollback! with { Key = row.StepKey } : _steps[row.StepKey];
            var result = row.Status == RunbookStepStatus.Running
                ? StepResult.Fail("interrupted", "Zelvo restarted while this step ran. Whether it took effect is not known, so it was not sent again.")
                : await RunStepAsync(step, row, cancellationToken);
            var now = time.GetUtcNow();
            Record(step, row, result, now);
            if (result.Ending is Ending.Wait or Ending.Person)
            {
                if (result.Ending == Ending.Person)
                {
                    run.Status = RunbookRunStatus.WaitingForPerson;
                }

                run.NextAttemptAt = result.Until ?? now;
                run.LeaseUntil = null;
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }

    // Task R2: nobody approved the run in time, an approver refused it, or it was stopped meanwhile.
    private async Task EndWaitingAsync(List<RunbookRunStep> rows, CancellationToken cancellationToken)
    {
        var stopped = _run.StopRequestedById is not null;
        var expired = _run.NextAttemptAt <= time.GetUtcNow() && _run.CreatedAt + Data.Mcp.McpAction.ApprovalWindow <= time.GetUtcNow();
        if (!stopped && _run.Code is null && !expired)
        {
            // Woken early: it goes on waiting.
            _run.NextAttemptAt = _run.CreatedAt + Data.Mcp.McpAction.ApprovalWindow;
            _run.LeaseUntil = null;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        foreach (var open in await db.McpActions.Where(a => a.RunbookRunId == _run.Id && a.Status == Data.Mcp.McpActionStatus.Pending).ToListAsync(cancellationToken))
        {
            open.Status = Data.Mcp.McpActionStatus.Expired;
        }

        Skip(rows);
        await EndAsync(stopped ? RunbookRunStatus.Stopped : _run.Code is null ? RunbookRunStatus.Expired : RunbookRunStatus.Rejected, rows, cancellationToken);
    }

    // Task R2: after its last step an automatic run waits for its alerts to clear (decision 13).
    // A run a person started ends with its steps: they see the alerts and judge the result themselves.
    private async Task<bool> StartVerifyingAsync(CancellationToken cancellationToken)
    {
        var minutes = RunbookRun.IsAutomatic(_run.Trigger) ? (RunbookDocuments.ReadAutomatic(_version.Automatic) ?? RunbookAutomatic.Default).VerifyMinutes : 0;
        if (_run.DryRun || minutes == 0 || await AlertStateAsync(cancellationToken) is null or nameof(AlertGroupState.Cleared))
        {
            return false;
        }

        var now = time.GetUtcNow();
        _run.Status = RunbookRunStatus.Verifying;
        _run.VerifyUntil = now.AddMinutes(minutes);
        _run.NextAttemptAt = now + VerifyEvery;
        _run.LeaseUntil = null;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task VerifyAsync(List<RunbookRunStep> rows, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await AlertStateAsync(cancellationToken) is null or nameof(AlertGroupState.Cleared))
        {
            await EndAsync(RunbookRunStatus.Succeeded, rows, cancellationToken);
        }
        else if (now >= _run.VerifyUntil)
        {
            // What it did stays: the steps themselves went through.
            _run.Code = "not-verified";
            _run.Error = "The alerts did not clear in time.";
            await EndAsync(RunbookRunStatus.Failed, rows, cancellationToken);
        }
        else
        {
            _run.NextAttemptAt = Earlier(now + VerifyEvery, _run.VerifyUntil!.Value);
            _run.LeaseUntil = null;
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static bool IsOpen(RunbookRunStep row) =>
        row.Status is RunbookStepStatus.Pending or RunbookStepStatus.Running or RunbookStepStatus.Waiting or RunbookStepStatus.WaitingForPerson;

    private static void Skip(IEnumerable<RunbookRunStep> rows)
    {
        foreach (var row in rows.Where(IsOpen))
        {
            row.Status = RunbookStepStatus.Skipped;
        }
    }

    // A failed step ends the forward steps; those done before it are undone in reverse order. A dry
    // run that went through shows every rollback step's request too, so its approver sees them.
    private async Task PrepareRollbackAsync(List<RunbookRunStep> rows, CancellationToken cancellationToken)
    {
        if (_run.Code is not null || rows.Any(r => r.Phase == RunbookPhase.Rollback))
        {
            return;
        }

        var failed = rows.Where(r => r.Phase == RunbookPhase.Forward && r.Status == RunbookStepStatus.Failed && !_steps[r.StepKey].ContinueOnFailure).OrderBy(r => r.Position).FirstOrDefault();
        if (failed is null && !(_run.DryRun && rows.All(r => !IsOpen(r))))
        {
            return;
        }

        if (failed is not null)
        {
            _run.Code = failed.Code ?? "step-failed";
            _run.Error = failed.Error;
            Skip(rows);
        }

        var position = 0;
        foreach (var done in rows.Where(r => r.Status == RunbookStepStatus.Succeeded && _steps[r.StepKey].Rollback is not null).OrderByDescending(r => r.Position).ToList())
        {
            var undo = new RunbookRunStep { RunId = _run.Id, Phase = RunbookPhase.Rollback, Position = position++, StepKey = done.StepKey };
            rows.Add(undo);
            db.RunbookRunSteps.Add(undo);
        }

        if (position > 0 && failed is not null)
        {
            _run.Status = RunbookRunStatus.RollingBack;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private RunbookRunStatus Outcome(List<RunbookRunStep> rows)
    {
        var undone = rows.Where(r => r.Phase == RunbookPhase.Rollback).ToList();
        if (undone.Any(r => r.Status == RunbookStepStatus.Failed))
        {
            _run.Code = "rollback-failed";
            return RunbookRunStatus.Failed;
        }

        return _run.Code is null ? RunbookRunStatus.Succeeded : undone.Count > 0 && !_run.DryRun ? RunbookRunStatus.RolledBack : RunbookRunStatus.Failed;
    }

    private void Record(RunbookStep step, RunbookRunStep row, StepResult result, DateTimeOffset now)
    {
        var output = result.Output is null ? null : RunbookDocuments.Cut(result.Output);
        if (output is not null)
        {
            foreach (var (key, value) in output.Where(_ => row.Phase == RunbookPhase.Forward))
            {
                _values[$"step.{row.StepKey}.{key}"] = value;
            }

            row.Output = RunbookTargets.Masked(output);
            _run.Working = RunbookDocuments.Write(_values);
        }

        if (result.Ending == Ending.Done && step.FailWhen is { Source.Length: > 0 } fail && !(_run.DryRun && step.Type != RunbookStepType.Script)
            && RunbookDocuments.Holds(fail.Operator, output?.GetValueOrDefault(fail.Source), RunbookDocuments.Fill(fail.Value, _values)))
        {
            result = StepResult.Fail("fail-condition", $"{fail.Source}: {output?.GetValueOrDefault(fail.Source)}");
        }

        switch (result.Ending)
        {
            case Ending.Wait:
                row.Status = RunbookStepStatus.Waiting;
                break;
            case Ending.Person:
                row.Status = RunbookStepStatus.WaitingForPerson;
                break;
            default:
                row.Status = result.Ending == Ending.Done ? RunbookStepStatus.Succeeded : RunbookStepStatus.Failed;
                row.Code = result.Code;
                row.Error = result.Message is null ? null : Shorten(PersonalDataMasker.MaskText(result.Message), RunbookRun.ErrorMaxLength);
                row.FinishedAt = now;
                break;
        }
    }

    // ---------------------------------------------------------------- steps

    private async Task<StepResult> RunStepAsync(RunbookStep step, RunbookRunStep row, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var first = row.Status == RunbookStepStatus.Pending;
        if (first)
        {
            row.StartedAt = now;
        }

        var deadline = row.StartedAt!.Value.AddSeconds(step.EffectiveTimeout);
        switch (step.Type)
        {
            case RunbookStepType.Wait:
                return first && !_run.DryRun ? new(Ending.Wait, Until: now.AddSeconds(step.WaitSeconds ?? 1)) : new(Ending.Done);
            case RunbookStepType.Confirm:
                row.Request = Shorten(PersonalDataMasker.MaskText(RunbookDocuments.Fill(step.Message?.En ?? step.Message?.Ar, _values)), RunbookRunStep.RequestMaxLength);
                return _run.DryRun ? new(Ending.Done) : first || now < deadline ? new(Ending.Person, Until: deadline) : StepResult.Fail("timeout", "Nobody confirmed in time.");
            case RunbookStepType.Check:
                return await CheckAsync(step, row, now, deadline, cancellationToken);
        }

        if (_parts.CheckOne(step) is { } problem)
        {
            return StepResult.Fail(problem.Code, $"{problem.Code}: {problem.Detail}");
        }

        // Written before anything is sent: if the API stops now, the step is not sent again.
        if (first || step.Type != RunbookStepType.Automation)
        {
            row.Status = RunbookStepStatus.Running;
            await db.SaveChangesAsync(cancellationToken);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Min(step.EffectiveTimeout, 300)));
        try
        {
            return step.Type switch
            {
                // The runner has the script's own time limit; a run cut off here would keep its token.
                RunbookStepType.Script => await ScriptAsync(step, row, cancellationToken),
                RunbookStepType.Connector => await ConnectorAsync(step, row, limit.Token),
                RunbookStepType.Mcp => await McpAsync(step, row, limit.Token),
                _ => await AutomationAsync(step, row, first, deadline, limit.Token),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StepResult.Fail("timeout", "The step did not answer within its time limit. Whether it took effect is not known.");
        }
        catch (Exception exception) when (exception is McpConnectionException or ConnectorException or SecretDecryptionException or HttpRequestException)
        {
            return StepResult.Fail(
                exception is McpConnectionException m ? m.Code : exception is ConnectorException c ? c.Code : exception is SecretDecryptionException ? "key-unreadable" : "failed", exception.Message);
        }
    }

    private async Task<StepResult> ScriptAsync(RunbookStep step, RunbookRunStep row, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleAsync(s => s.Id == step.Script!.ScriptId, cancellationToken);
        var version = await db.ScriptVersions.SingleAsync(v => v.Id == step.Script!.VersionId, cancellationToken);
        var fields = ScriptDocuments.ReadFields(version.Inputs);
        var input = new JsonObject();
        foreach (var field in fields)
        {
            if (step.Inputs.TryGetValue(field.Key, out var template) && RunbookDocuments.Fill(template, _values) is { Length: > 0 } text)
            {
                input[field.Key] = ScriptDocuments.Typed(field.Type, text);
            }
        }

        row.Request = Shorten($"{script.Key} v{version.Number.ToString(CultureInfo.InvariantCulture)}\n{RunbookTargets.Masked(input)}", RunbookRunStep.RequestMaxLength);
        if (ScriptDocuments.CheckInput(fields, input) is { Count: > 0 } problems)
        {
            return StepResult.Fail("input-invalid", string.Join(' ', problems));
        }

        var scriptRun = new ScriptRun
        {
            TenantId = _run.TenantId, ScriptId = script.Id, Trigger = _run.DryRun ? ScriptRunTrigger.Test : ScriptRunTrigger.Action, DryRun = _run.DryRun,
            TicketId = _run.TicketId, RequestedById = _run.RequestedById,
        };
        db.ScriptRuns.Add(scriptRun);
        // Known before the script calls back: it then sees only the client this run works for.
        row.ScriptRunId = scriptRun.Id;
        var execution = await scripts.ExecuteAsync(scriptRun, script, version, input, queued: false, cancellationToken);
        var output = Sample(step);
        foreach (var (key, value) in execution.Result.Output ?? [])
        {
            output[key] = ScriptDocuments.Text(value);
        }

        if (execution.Result.Succeeded)
        {
            return new(Ending.Done, output);
        }

        // A dry run stops a script at the first change it would make: that is as far as it can show.
        return _run.DryRun && execution.Result.Code == "script-dry-run"
            ? new(Ending.Done, output, "script-dry-run", "The script reached a change; a dry run makes none.")
            : StepResult.Fail(execution.Result.Code ?? "script-failed", execution.Result.Message ?? "The script failed.");
    }

    private async Task<StepResult> ConnectorAsync(RunbookStep step, RunbookRunStep row, CancellationToken cancellationToken)
    {
        var (outcome, shown) = await CallAsync(step, step.Connector!.ConnectorId, step.Connector.Operation, null, cancellationToken);
        row.Request = Shorten(shown, RunbookRunStep.RequestMaxLength);
        if (outcome is null)
        {
            return new(Ending.Done, Sample(step));
        }

        row.ExternalReference = outcome.ExternalRef is { } reference ? Shorten(reference, RunbookRunStep.ReferenceMaxLength) : null;
        return outcome.Ok ? new(Ending.Done, Results(outcome)) : Refused(outcome);
    }

    private async Task<StepResult> McpAsync(RunbookStep step, RunbookRunStep row, CancellationToken cancellationToken)
    {
        var tool = _parts.Tool(step.Mcp!.ServerId, step.Mcp.Tool)!;
        var arguments = new JsonObject();
        foreach (var (key, template) in step.Inputs)
        {
            if (RunbookDocuments.Fill(template, _values) is { Length: > 0 } text)
            {
                arguments[key] = RunbookDocuments.ForSchema(tool.InputSchema, key, text);
            }
        }

        row.Request = Shorten($"{tool.Name}\n{RunbookTargets.Masked(arguments)}", RunbookRunStep.RequestMaxLength);
        if (_run.DryRun)
        {
            return new(Ending.Done, Sample(step));
        }

        using var json = JsonDocument.Parse(arguments.ToJsonString());
        var answer = await tools.CallApprovedAsync(new AiToolCall(step.Mcp.ServerId, tool.Name, json.RootElement.Clone()), cancellationToken);
        if (answer.ErrorCode is not null || answer.Result is not { IsError: false } result)
        {
            return StepResult.Fail(answer.ErrorCode ?? "tool-error", answer.Result?.Text ?? "The tool answered with an error.");
        }

        return new(Ending.Done, OutputOf(result.Text));
    }

    // Starts the job on the customer's platform, then looks at its state until it ends or its time is up.
    private async Task<StepResult> AutomationAsync(RunbookStep step, RunbookRunStep row, bool first, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        var job = step.Automation!;
        if (first)
        {
            var (started, shown) = await CallAsync(step, job.ConnectorId, job.Start, null, cancellationToken);
            row.Request = Shorten(shown, RunbookRunStep.RequestMaxLength);
            if (started is null)
            {
                var sample = Sample(step);
                sample.TryAdd(job.StatusResult, job.Succeeded![0]);
                return new(Ending.Done, sample);
            }

            if (!started.Ok)
            {
                return Refused(started);
            }

            if (string.IsNullOrWhiteSpace(started.ExternalRef))
            {
                return StepResult.Fail("job-id-missing", "The platform started a job but gave no id to follow it by.");
            }

            row.ExternalReference = Shorten(started.ExternalRef, RunbookRunStep.ReferenceMaxLength);
            var output = Results(started);
            output["jobId"] = started.ExternalRef;
            return new(Ending.Wait, output, Until: time.GetUtcNow().AddSeconds(job.PollSeconds));
        }

        row.Attempts++;
        var (status, _) = await CallAsync(step, job.ConnectorId, job.Status, row.ExternalReference, cancellationToken);
        // What earlier looks read, unmasked (the row keeps the masked copy).
        var prefix = $"step.{row.StepKey}.";
        var known = row.Phase == RunbookPhase.Forward
            ? _values.Where(v => v.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(v => v.Key[prefix.Length..], v => v.Value, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        if (status is { Ok: true })
        {
            foreach (var (key, value) in Results(status))
            {
                known[key] = value;
            }
        }

        known["jobId"] = row.ExternalReference;
        var state = known.GetValueOrDefault(job.StatusResult)?.Trim();
        var succeeded = status is { Ok: true } && job.Succeeded!.Contains(state, StringComparer.OrdinalIgnoreCase);
        var failed = status is { Ok: true } && !succeeded && (job.Failed ?? []).Contains(state, StringComparer.OrdinalIgnoreCase);
        if (!succeeded && !failed)
        {
            // An unanswered look is tried again: the job goes on without it.
            var now = time.GetUtcNow();
            return now < deadline ? new(Ending.Wait, known, Until: Earlier(now.AddSeconds(job.PollSeconds), deadline))
                : StepResult.Fail("timeout", $"The job {row.ExternalReference} did not end in time ({state ?? status?.Error}). It may still be running on the platform.", known);
        }

        if (!string.IsNullOrWhiteSpace(job.Output))
        {
            var (text, _) = await CallAsync(step, job.ConnectorId, job.Output, row.ExternalReference, cancellationToken);
            foreach (var (key, value) in text is { Ok: true } ? Results(text) : [])
            {
                known[key] = value;
            }
        }

        return succeeded ? new(Ending.Done, known) : StepResult.Fail("job-failed", $"The job {row.ExternalReference} ended as {state}.", known);
    }

    private async Task<StepResult> CheckAsync(RunbookStep step, RunbookRunStep row, DateTimeOffset now, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        var check = step.Check!;
        row.Attempts++;
        var source = RunbookDocuments.SourceStep(check.Condition.Source);
        // Another try reads the value again when the step it came from only reads.
        if (row.Attempts > 1 && source is not null && _steps.GetValueOrDefault(source) is { } from && _parts.OnlyReads(from))
        {
            await ReadAgainAsync(from, cancellationToken);
        }

        var actual = check.Condition.Source == "alert.state" ? await AlertStateAsync(cancellationToken) : _values.GetValueOrDefault(check.Condition.Source);
        var expected = RunbookDocuments.Fill(check.Condition.Value, _values);
        row.Request = Shorten(PersonalDataMasker.MaskText($"{check.Condition.Source} {check.Condition.Operator} {expected}".TrimEnd()), RunbookRunStep.RequestMaxLength);
        var output = new Dictionary<string, string?>(StringComparer.Ordinal) { ["value"] = actual };
        // The alert is still there while a dry run looks at it: its state is shown, not judged.
        if (RunbookDocuments.Holds(check.Condition.Operator, actual, expected) || (_run.DryRun && check.Condition.Source == "alert.state"))
        {
            return new(Ending.Done, output);
        }

        return !_run.DryRun && row.Attempts < check.Attempts && now < deadline
            ? new(Ending.Wait, output, Until: Earlier(now.AddSeconds(check.DelaySeconds), deadline))
            : StepResult.Fail("check-failed", $"{check.Condition.Source}: {actual}", output);
    }

    private async Task ReadAgainAsync(RunbookStep step, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Min(step.EffectiveTimeout, 300)));
        try
        {
            // A row of its own that is never saved: the step's record stays as it was.
            var again = await (step.Type == RunbookStepType.Connector
                ? ConnectorAsync(step, new RunbookRunStep { StepKey = step.Key }, limit.Token) : McpAsync(step, new RunbookRunStep { StepKey = step.Key }, limit.Token));
            foreach (var (key, value) in again.Ending == Ending.Done && again.Output is { } output ? RunbookDocuments.Cut(output) : [])
            {
                _values[$"step.{step.Key}.{key}"] = value;
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is OperationCanceledException or McpConnectionException or ConnectorException or SecretDecryptionException or HttpRequestException)
        {
            // Not answered this time: the check goes by the last value.
        }
    }

    private async Task<string?> AlertStateAsync(CancellationToken cancellationToken) =>
        _run.AlertGroupId is { } group
            ? (await db.AlertGroups.AsNoTracking().Where(g => g.Id == group).Select(g => (AlertGroupState?)g.State).FirstOrDefaultAsync(cancellationToken))?.ToString() : null;

    // An operation with the step's inputs as {{input.*}}; a dry run only renders it (no outcome).
    private async Task<(RestOutcome? Outcome, string Shown)> CallAsync(RunbookStep step, Guid connectorId, string operationKey, string? jobId, CancellationToken cancellationToken)
    {
        var (connector, rs) = _parts.Rest(connectorId)!.Value;
        var operation = rs.Operations.First(o => o.Key == operationKey);
        var values = await rest.ValuesAsync(connector.Id, _ticket, cancellationToken);
        if (_ticket is null)
        {
            // Without a ticket ValuesAsync gives samples for the test button: they must never be sent.
            foreach (var key in values.Keys.Where(k => k != "tenant.name").ToList())
            {
                values[key] = null;
            }
        }

        foreach (var (key, template) in step.Inputs)
        {
            values[$"input.{key}"] = RunbookDocuments.Fill(template, _values);
        }

        values["input.jobId"] = jobId;
        if (_run.DryRun)
        {
            return (null, RestRunner.Prepare(rs, operation, values).Shown);
        }

        var log = new ExchangeLog();
        try
        {
            var credential = await ConnectorSecrets.ReadAsync(secrets, connector, cancellationToken);
            var outcome = await rest.RunAsync(connector, rs, credential, operation, values, log, cancellationToken);
            return (outcome, outcome.Request);
        }
        finally
        {
            ExchangeRecorder.Record(db, connector, operation.Key, log, time.GetUtcNow());
        }
    }

    private static StepResult Refused(RestOutcome outcome) =>
        StepResult.Fail(outcome.Error?.Split(':')[0] is { Length: > 0 and <= RunbookRun.CodeMaxLength } code ? code : "refused",
            outcome.Error ?? $"The other system answered {outcome.Status?.ToString(CultureInfo.InvariantCulture)}.", Results(outcome));

    private static Dictionary<string, string?> Results(RestOutcome outcome)
    {
        var output = outcome.Results.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
        if (outcome.Status is { } status)
        {
            output.TryAdd("httpStatus", status.ToString(CultureInfo.InvariantCulture));
        }

        return output;
    }

    // A tool's text, with the values of a JSON object it holds.
    private static Dictionary<string, string?> OutputOf(string text)
    {
        var output = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            foreach (var (key, value) in JsonNode.Parse(text) as JsonObject ?? [])
            {
                if (output.Count < ScriptField.MaxFields && ScriptDocuments.FieldKey().IsMatch(key))
                {
                    output[key] = ScriptDocuments.Text(value);
                }
            }
        }
        catch (JsonException)
        {
            // Plain text.
        }

        output["text"] = text;
        return output;
    }

    private static Dictionary<string, string?> Sample(RunbookStep step) => step.SampleOutput.ToDictionary(s => s.Key, s => (string?)s.Value, StringComparer.Ordinal);

    // ---------------------------------------------------------------- the end

    private async Task EndAsync(RunbookRunStatus status, List<RunbookRunStep> rows, CancellationToken cancellationToken)
    {
        // Task R2: first, so that people have the incident before the run counts as over.
        if (!_run.DryRun && RunbookRun.IsAutomatic(_run.Trigger))
        {
            await automation.EndingAsync(_run, _runbook, _version, status, cancellationToken);
        }

        var now = time.GetUtcNow();
        _run.Status = status;
        _run.FinishedAt = now;
        _run.Working = null;
        _run.NextAttemptAt = null;
        _run.LeaseUntil = null;
        // A dry run keeps its sample output for the approver; both kinds of row are already masked.
        if (!_run.DryRun)
        {
            var language = await LanguageAsync(cancellationToken);
            var note = Note(language, status, rows);
            await CloseChangeAsync(status, note, now, cancellationToken);
            if (_run.TicketId is { } ticketId)
            {
                db.TicketComments.Add(new TicketComment
                {
                    TicketId = ticketId, Visibility = CommentVisibility.Internal, Body = Shorten(note, 20_000), Language = language,
                    AuthorId = await RunbookStarter.AccountAsync(db, _runbook, cancellationToken), ByStaff = true, CreatedAt = now,
                });
            }

            await db.Runbooks.Where(r => r.Id == _runbook.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastRunAt, now), cancellationToken);
        }

        var details = RunbookStarter.Details(_run, _version);
        details["outcome"] = status.ToString();
        details["code"] = _run.Code;
        audit.Add(_run.DryRun ? AuditCategory.Admin : AuditCategory.Change, _run.DryRun ? "runbooks.dry-run.finished" : "runbooks.run.finished", "runbook", _runbook.Id.ToString(), details);
        await db.SaveChangesAsync(cancellationToken);
    }

    private string Note(string language, RunbookRunStatus status, List<RunbookRunStep> rows)
    {
        string Term(string key) => NotificationTexts.For(language).Terms.GetValueOrDefault(key) ?? key;
        var lines = new List<string>
        {
            Term("runbook.note").Replace("{{name}}", _runbook.Name.GetOrFallback(language) ?? _runbook.Key, StringComparison.Ordinal)
                .Replace("{{run}}", _run.Number, StringComparison.Ordinal).Replace("{{outcome}}", Term($"runbook.status.{status}"), StringComparison.Ordinal),
        };
        foreach (var row in rows.OrderBy(r => r.Phase).ThenBy(r => r.Position))
        {
            var step = row.Phase == RunbookPhase.Rollback ? _steps[row.StepKey].Rollback! : _steps[row.StepKey];
            var line = $"- {(row.Phase == RunbookPhase.Rollback ? Term("runbook.undo") + " " : string.Empty)}{step.Name.GetOrFallback(language) ?? row.StepKey}: {Term($"runbook.step.{row.Status}")}";
            var output = RunbookDocuments.ReadValues(row.Output).Where(o => o.Key != "httpStatus" && !string.IsNullOrWhiteSpace(o.Value)).Take(5)
                .Select(o => $"{o.Key}: {Shorten(o.Value!.ReplaceLineEndings(" "), 200)}");
            var tail = row.Status == RunbookStepStatus.Failed ? row.Error : string.Join("; ", output);
            lines.Add(string.IsNullOrWhiteSpace(tail) ? line : $"{line} ({tail})");
        }

        // Task R2: why it ended although no step failed.
        if (_run.Code is "not-verified" or "automation-paused")
        {
            lines.Add(Term(_run.Code == "not-verified" ? "runbook.not-verified" : "runbook.held.automation-paused"));
        }

        return string.Join('\n', lines);
    }

    // The run's own standard change: closed as successful, or left for the change manager's review.
    private async Task CloseChangeAsync(RunbookRunStatus status, string note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_run.OwnsChange || _run.ChangeId is not { } changeId
            || await ChangeCore.Changes(db).SingleOrDefaultAsync(t => t.Id == changeId, cancellationToken) is not { } ticket || ChangeCore.StageOf(ticket) != ChangeStage.Implementation)
        {
            return;
        }

        TicketWorkflow.Apply(ticket, TicketState.Resolved, null, Shorten(note, 4000), now);
        ticket.Change!.ActualEnd = now;
        ticket.UpdatedAt = now;
        await RequestTasks.CancelOpenAsync(db, ticket.Id, now, cancellationToken);
        if (status == RunbookRunStatus.Succeeded)
        {
            ticket.Change.Outcome = ChangeOutcome.Successful;
            ticket.Change.ReviewNotes = _run.Number;
            ticket.Change.ReviewedAt = now;
            ticket.Change.Closure = ChangeClosure.Completed;
            TicketWorkflow.Apply(ticket, TicketState.Closed, null, null, now);
        }

        indexer.Upsert(ChangeSearch.Document(ticket, await ChangeSearch.StaffRolesAsync(db, cancellationToken)));
    }

    // ---------------------------------------------------------------- helpers

    // What the steps change is in the audit log as the person who started the run, naming the run.
    private async Task ActAsRequesterAsync(CancellationToken cancellationToken)
    {
        if (_run.RequestedById is { } personId && await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == personId, cancellationToken) is { } person)
        {
            actor.SetActor(AuditActorType.User, person.Id.ToString(), person.DisplayName ?? person.Email);
        }

        actor.SetMetadata("runbook", _runbook.Number);
        actor.SetMetadata("runbookRun", _run.Number);
        if (RunbookRun.IsAutomatic(_run.Trigger))
        {
            actor.SetMetadata("runbookTrigger", _run.Trigger.ToString());
        }

        var approvers = await db.McpActions.AsNoTracking().Where(a => a.RunbookRunId == _run.Id && a.Status == Data.Mcp.McpActionStatus.Succeeded && a.DecidedById != null)
            .Select(a => a.DecidedById!.Value).ToListAsync(cancellationToken);
        if (approvers.Count > 0)
        {
            actor.SetMetadata("approvedBy", string.Join(',', approvers));
        }
    }

    private async Task<string> LanguageAsync(CancellationToken cancellationToken) =>
        (await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken)) is LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;

    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static string Shorten(string value, int max) => value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}
