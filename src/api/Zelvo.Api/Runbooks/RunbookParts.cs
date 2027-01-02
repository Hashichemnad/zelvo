using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Connectors;
using Zelvo.Data.Mcp;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Scripts;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// What a runbook's steps use: scripts, REST connectors and customers' MCP servers. Steps pin the
/// script version, connector operation and tool as they were when the step was saved (decision 10
/// of the Phase 4 plan), so nothing can change under an approved runbook.
/// </summary>
internal sealed class RunbookParts
{
    private Dictionary<Guid, Script> _scripts = [];
    private Dictionary<Guid, ScriptVersion> _versions = [];
    private Dictionary<Guid, Connector> _connectors = [];
    private Dictionary<Guid, McpServerConnection> _servers = [];

    /// <summary>The steps with their rollback steps.</summary>
    public static IEnumerable<RunbookStep> All(IEnumerable<RunbookStep> steps) =>
        steps.SelectMany(s => s.Rollback is { } undo ? new[] { s, undo with { Key = s.Key } } : [s]);

    public static async Task<RunbookParts> LoadAsync(ZelvoDbContext db, IEnumerable<RunbookStep> steps, CancellationToken cancellationToken)
    {
        var all = All(steps).ToList();
        var scripts = all.Select(s => s.Script?.ScriptId).OfType<Guid>().Distinct().ToList();
        var connectors = all.Select(s => s.Connector?.ConnectorId ?? s.Automation?.ConnectorId).OfType<Guid>().Distinct().ToList();
        var servers = all.Select(s => s.Mcp?.ServerId).OfType<Guid>().Distinct().ToList();
        return new RunbookParts
        {
            _scripts = scripts.Count == 0 ? [] : await db.Scripts.AsNoTracking().Where(s => scripts.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken),
            _versions = scripts.Count == 0 ? [] : await db.ScriptVersions.AsNoTracking()
                .Where(v => scripts.Contains(v.ScriptId) && (v.State == ScriptVersionState.Approved || v.State == ScriptVersionState.Superseded)).ToDictionaryAsync(v => v.Id, cancellationToken),
            _connectors = connectors.Count == 0 ? [] : await db.Connectors.AsNoTracking().Where(c => connectors.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken),
            _servers = servers.Count == 0 ? [] : await db.McpServers.AsNoTracking().Where(s => servers.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken),
        };
    }

    /// <summary>Parts that are not in the database: a connector package's, while it is checked (task R3).</summary>
    public static RunbookParts Of(IEnumerable<(Script Script, ScriptVersion Version)> scripts, IEnumerable<Connector> connectors)
    {
        var all = scripts.ToList();
        return new RunbookParts
        {
            _scripts = all.Select(s => s.Script).DistinctBy(s => s.Id).ToDictionary(s => s.Id),
            _versions = all.Select(s => s.Version).DistinctBy(v => v.Id).ToDictionary(v => v.Id),
            _connectors = connectors.DistinctBy(c => c.Id).ToDictionary(c => c.Id),
        };
    }

    public Script? Script(Guid id) => _scripts.GetValueOrDefault(id);

    public ScriptVersion? Version(Guid? id) => id is { } v ? _versions.GetValueOrDefault(v) : null;

    /// <summary>An active REST connector with its settings.</summary>
    public (Connector Connector, RestSettings Settings)? Rest(Guid id) =>
        _connectors.GetValueOrDefault(id) is { Active: true, Kind: ConnectorKind.Rest } connector && ConnectorSettings.Read(connector.Settings).Rest is { } settings ? (connector, settings) : null;

    /// <summary>A tool administrators turned on.</summary>
    public McpServerToolSetting? Tool(Guid serverId, string name) =>
        _servers.GetValueOrDefault(serverId) is { Status: McpServerStatus.Active } server
            ? McpServerToolSetting.Read(server.Tools).FirstOrDefault(t => t.Name == name && t.Enabled && !t.Missing) : null;

    /// <summary>What a person reads as the step's target ("connector: operation").</summary>
    public string? Describe(RunbookStep step) => step.Type switch
    {
        RunbookStepType.Script when step.Script is { } s => _scripts.GetValueOrDefault(s.ScriptId)?.Key,
        RunbookStepType.Connector when step.Connector is { } c => $"{_connectors.GetValueOrDefault(c.ConnectorId)?.Name}: {c.Operation}",
        RunbookStepType.Mcp when step.Mcp is { } m => $"{_servers.GetValueOrDefault(m.ServerId)?.Name}: {m.Tool}",
        RunbookStepType.Automation when step.Automation is { } a => $"{_connectors.GetValueOrDefault(a.ConnectorId)?.Name}: {a.Start}",
        _ => null,
    };

    /// <summary>The hash of a connector's address, sign-in and <paramref name="operations"/>.</summary>
    public static string? PinOf((Connector Connector, RestSettings Settings)? rest, params string?[] operations)
    {
        if (rest is not { } r)
        {
            return null;
        }

        var used = operations.OfType<string>().Select(key => r.Settings.Operations.FirstOrDefault(o => o.Key == key)).ToList();
        return used.Any(o => o is null) ? null : RunbookDocuments.HashText(RunbookDocuments.Write(new
        {
            r.Settings.BaseUrl, auth = r.Settings.Auth.ToString(), r.Settings.AuthHeader, r.Settings.Username, r.Settings.TokenUrl, r.Settings.ClientId, r.Settings.Scope,
            headers = r.Settings.Headers.OrderBy(h => h.Key, StringComparer.Ordinal).ToList(),
            operations = used,
        }));
    }

    private static string? PinOf(McpServerToolSetting? tool) =>
        tool is null ? null : RunbookDocuments.HashText($"{tool.Name}\n{tool.ChangesData}\n{tool.InputSchema?.GetRawText()}");

    private static string?[] Operations(RunbookAutomationStep job) => [job.Start, job.Status, string.IsNullOrWhiteSpace(job.Output) ? null : job.Output];

    /// <summary>The step with its parts pinned as they are now.</summary>
    public RunbookStep Pin(RunbookStep step)
    {
        var pinned = step.Type switch
        {
            RunbookStepType.Script when step.Script is { } s => step with { Script = s with { VersionId = _scripts.GetValueOrDefault(s.ScriptId)?.CurrentVersionId } },
            RunbookStepType.Connector when step.Connector is { } c => step with { Connector = c with { Pin = PinOf(Rest(c.ConnectorId), c.Operation) } },
            RunbookStepType.Automation when step.Automation is { } a => step with { Automation = a with { Pin = PinOf(Rest(a.ConnectorId), Operations(a)) } },
            RunbookStepType.Mcp when step.Mcp is { } m && Tool(m.ServerId, m.Tool) is var tool => step with { Mcp = m with { ChangesData = tool?.ChangesData ?? true, Pin = PinOf(tool) } },
            _ => step,
        };
        return step.Rollback is { } undo ? pinned with { Rollback = Pin(undo) } : pinned;
    }

    /// <summary>Whether the step only reads, so a check may ask again.</summary>
    public bool OnlyReads(RunbookStep step) => step.Type switch
    {
        RunbookStepType.Connector when step.Connector is { } c => Rest(c.ConnectorId)?.Settings.Operations.FirstOrDefault(o => o.Key == c.Operation)?.Method == "GET",
        RunbookStepType.Mcp => step.Mcp is { ChangesData: false },
        _ => false,
    };

    /// <summary>What stops the steps from running as they were saved.</summary>
    public List<RunbookProblem> Check(IEnumerable<RunbookStep> steps)
    {
        var problems = new List<RunbookProblem>();
        foreach (var step in All(steps))
        {
            Check(step, problems);
        }

        return problems;
    }

    /// <summary>The problem of one step at the moment it runs, if any.</summary>
    public RunbookProblem? CheckOne(RunbookStep step)
    {
        var problems = new List<RunbookProblem>();
        Check(step, problems);
        return problems.FirstOrDefault();
    }

    private void Check(RunbookStep step, List<RunbookProblem> problems)
    {
        void Add(string code, string? detail = null) => problems.Add(new(step.Key, code, detail));
        void Given(IEnumerable<string> needed, IEnumerable<string> known)
        {
            foreach (var key in needed.Where(k => step.Inputs is null || !step.Inputs.TryGetValue(k, out var t) || string.IsNullOrWhiteSpace(t)))
            {
                Add("input-missing", key);
            }

            foreach (var key in (step.Inputs?.Keys ?? Enumerable.Empty<string>()).Except(known, StringComparer.Ordinal))
            {
                Add("input-unknown", key);
            }
        }

        switch (step.Type)
        {
            case RunbookStepType.Script when step.Script is { } s:
                if (Script(s.ScriptId) is not { Active: true } script || Version(s.VersionId) is not { } version || version.ScriptId != script.Id)
                {
                    Add("script-not-approved", Script(s.ScriptId)?.Key);
                    break;
                }

                var fields = ScriptDocuments.ReadFields(version.Inputs);
                Given(fields.Where(f => f.Required).Select(f => f.Key), fields.Select(f => f.Key));
                break;
            case RunbookStepType.Connector when step.Connector is { } c:
                if (Rest(c.ConnectorId) is not { } rest || rest.Settings.Operations.FirstOrDefault(o => o.Key == c.Operation) is not { } operation)
                {
                    Add("connector-unavailable", c.Operation);
                }
                else if (c.Pin != PinOf(rest, c.Operation))
                {
                    Add("connector-changed", c.Operation);
                }
                else
                {
                    Given(RestSettings.InputsOf(operation), RestSettings.InputsOf(operation));
                }

                break;
            case RunbookStepType.Automation when step.Automation is { } a:
                if (Rest(a.ConnectorId) is not { } platform || PinOf(platform, Operations(a)) is not { } pin)
                {
                    Add("connector-unavailable", a.Start);
                    break;
                }

                if (a.Pin != pin)
                {
                    Add("connector-changed", a.Start);
                    break;
                }

                var start = platform.Settings.Operations.First(o => o.Key == a.Start);
                var status = platform.Settings.Operations.First(o => o.Key == a.Status);
                if (string.IsNullOrWhiteSpace(start.ExternalRefPath) || status.Method != "GET" || !RestSettings.InputsOf(status).Contains("jobId", StringComparer.Ordinal)
                    || status.Results.All(r => r.Key != a.StatusResult))
                {
                    Add("automation-operations", a.Status);
                    break;
                }

                var inputs = Operations(a).OfType<string>().SelectMany(key => RestSettings.InputsOf(platform.Settings.Operations.First(o => o.Key == key)))
                    .Where(k => k != "jobId").Distinct(StringComparer.Ordinal).ToList();
                Given(inputs, inputs);
                break;
            case RunbookStepType.Mcp when step.Mcp is { } m:
                if (Tool(m.ServerId, m.Tool) is not { } tool)
                {
                    Add("tool-unavailable", m.Tool);
                }
                else if (m.Pin != PinOf(tool))
                {
                    Add("tool-changed", m.Tool);
                }

                break;
        }
    }
}
