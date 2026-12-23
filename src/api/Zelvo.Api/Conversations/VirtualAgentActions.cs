using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Api.Identity;
using Zelvo.Api.Mcp;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Channels;
using Zelvo.Data.Connectors;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Mcp;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Integrations;
using Zelvo.Scripts;
using Zelvo.Secrets;

namespace Zelvo.Api.Conversations;

/// <summary>How an action ended.</summary>
/// <param name="Succeeded">It did what was asked.</param>
/// <param name="Details">What to tell the person (values a connector or script gave back), if anything.</param>
/// <param name="Code">Why not.</param>
/// <param name="Message">Explanation for the AI log of actions (never shown to the person as it is).</param>
/// <param name="TicketId">The ticket it was about.</param>
internal sealed record ActionResult(bool Succeeded, string? Details, string? Code = null, string? Message = null, Guid? TicketId = null)
{
    public static ActionResult Failed(string code, string message) => new(false, null, code, message);
}

/// <summary>
/// Carries out the virtual agent's approved actions (module 23, task V2; decision 15 built as
/// recommended): a tool of Zelvo's own MCP server run as the AI agent the administrator chose, a
/// tool of a customer's MCP server, an operation of an E7 REST connector or an X1 script. Every
/// action is an <see cref="McpAction"/> (the record AI approvals list) and everything it changes is
/// in the audit log with the actor AI agent on behalf of the person. Zelvo tools only ever act on
/// the person's own tickets and as the person for requester names.
/// </summary>
internal sealed class VirtualAgentActions(
    IServiceScopeFactory scopes, ZelvoDbContext db, ITenantContext tenant, IAuditContext caller, TimeProvider time)
{
    /// <summary>Name of the virtual agent as audit actor.</summary>
    public const string ActorId = "virtual-agent";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Arguments of Zelvo tools that name a ticket: they must be the person's own.</summary>
    private static readonly string[] TicketArguments = ["incident", "request", "serviceRequest", "ticket", "number"];

    /// <summary>Arguments of Zelvo tools and scripts filled from the person, never from what they type.</summary>
    public static IReadOnlyDictionary<string, Func<UserAccount, string?>> PersonArguments { get; } = new Dictionary<string, Func<UserAccount, string?>>(StringComparer.Ordinal)
    {
        ["requesterEmail"] = p => p.Email,
        ["personEmail"] = p => p.Email,
        ["personName"] = p => p.DisplayName,
        ["personPhone"] = p => p.Phone,
        ["personEmployeeId"] = p => p.EmployeeId,
    };

    /// <summary>The inputs of an action.</summary>
    public static List<VirtualAgentActionInput> InputsOf(VirtualAgentAction action) =>
        JsonSerializer.Deserialize<List<VirtualAgentActionInput>>(action?.Inputs ?? "[]", Json) ?? [];

    /// <summary>Writes inputs for storing.</summary>
    public static string WriteInputs(IEnumerable<VirtualAgentActionInput> inputs) => JsonSerializer.Serialize(inputs, Json);

    /// <summary>The permission an approver of the action needs: a Zelvo tool's own, else <c>virtualagent.approve</c>.</summary>
    public static string ApproverPermission(VirtualAgentAction action) =>
        action?.Kind == VirtualAgentActionKind.ZelvoTool && action.Tool is { } name && McpTools.Find(name)?.Permission is { } permission ? permission : Permissions.VirtualAgentApprove;

    /// <summary>
    /// Records the person's request of <paramref name="action"/>: waiting for a member of staff, or
    /// carried out now. Saves.
    /// </summary>
    public async Task<(McpAction Record, ActionResult? Result)> RequestAsync(
        VirtualAgentAction action, ChatSession session, UserAccount? person, IReadOnlyDictionary<string, string> inputs, string summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(session);
        var now = time.GetUtcNow();
        var staff = action.Approval == VirtualAgentApproval.StaffApproves;
        var record = new McpAction
        {
            ApiClientId = action.Kind == VirtualAgentActionKind.ZelvoTool ? action.AgentClientId : null,
            VirtualAgentActionId = action.Id,
            OnBehalfOfId = person?.Id,
            ChatSessionId = session.Id,
            Tool = $"va_{action.Key}",
            Permission = ApproverPermission(action),
            Arguments = JsonSerializer.Serialize(inputs, Json),
            Summary = Cut(summary, McpAction.SummaryMaxLength),
            ApprovalRequired = staff,
            RequestedAt = now,
            ExpiresAt = staff ? now + McpAction.ApprovalWindow : null,
        };
        db.McpActions.Add(record);
        await db.SaveChangesAsync(cancellationToken);
        if (staff)
        {
            return (record, null);
        }

        var result = await RunAsync(action, record, person, inputs, null, cancellationToken);
        return (record, result);
    }

    /// <summary>Carries out <paramref name="record"/> of <paramref name="action"/> and records how it ended (in a scope of its own).</summary>
    public async Task<ActionResult> RunAsync(
        VirtualAgentAction action, McpAction record, UserAccount? person, IReadOnlyDictionary<string, string> inputs, UserAccount? approver, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(record);
        ActionResult result;
        try
        {
            result = !action.Active ? ActionResult.Failed("action-off", "The action was switched off.")
                : action.Kind switch
                {
                    VirtualAgentActionKind.ZelvoTool => await ZelvoToolAsync(action, record, person, inputs, approver, cancellationToken),
                    VirtualAgentActionKind.McpTool => await McpToolAsync(action, record, person, inputs, approver, cancellationToken),
                    VirtualAgentActionKind.Connector => await ConnectorAsync(action, record, person, approver, cancellationToken),
                    _ => await ScriptAsync(action, record, person, inputs, approver, cancellationToken),
                };
        }
        catch (Exception exception) when (exception is McpConnectionException or ConnectorException or SecretDecryptionException or HttpRequestException)
        {
            result = ActionResult.Failed(exception is McpConnectionException m ? m.Code : exception is ConnectorException c ? c.Code : "failed", exception.Message);
        }

        // Saved through a scope of its own, so it is kept whatever happened to the change.
        await using var scope = Scope(action, record, person, approver, out _);
        var scopedDb = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        var stored = await scopedDb.McpActions.SingleAsync(a => a.Id == record.Id, cancellationToken);
        stored.Status = result.Succeeded ? McpActionStatus.Succeeded : McpActionStatus.Failed;
        stored.CompletedAt = time.GetUtcNow();
        stored.Result = result.Details is null ? null : JsonSerializer.Serialize(new { details = PersonalDataMasker.MaskText(result.Details) });
        stored.ErrorCode = result.Code is { } code ? Cut(code, McpAction.ErrorCodeMaxLength) : null;
        stored.Error = result.Message is { } message ? Cut(PersonalDataMasker.MaskText(message), McpAction.ErrorMaxLength) : null;
        stored.TicketId ??= result.TicketId;
        scope.ServiceProvider.GetRequiredService<IAuditLog>().Add(AuditCategory.Change, "channels.virtual-agent.action", "virtual_agent_action", action.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["details"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["action"] = action.Key, ["kind"] = action.Kind.ToString(), ["mcpActionId"] = record.Id.ToString(), ["outcome"] = result.Succeeded ? "succeeded" : result.Code,
                    ["onBehalfOf"] = person?.Id.ToString(),
                },
            });
        await scopedDb.SaveChangesAsync(cancellationToken);
        McpTelemetry.Record(record.Tool, result.Succeeded ? "succeeded" : "failed");
        return result;
    }

    // A tool of Zelvo's own MCP server, as the AI agent the administrator chose, on the person's own tickets only.
    private async Task<ActionResult> ZelvoToolAsync(
        VirtualAgentAction action, McpAction record, UserAccount? person, IReadOnlyDictionary<string, string> inputs, UserAccount? approver, CancellationToken cancellationToken)
    {
        var agent = action.AgentClientId is { } clientId ? await McpRunner.LoadAgentAsync(db, clientId, cancellationToken) : null;
        if (agent is null || !agent.Client.IsUsable(time.GetUtcNow()))
        {
            return ActionResult.Failed("agent-not-available", "The AI agent the action runs as was revoked, expired or is no longer set up for the MCP server.");
        }

        await using var scope = Scope(action, record, person, approver, out var audit);
        audit.SetActor(AuditActorType.AiAgent, agent.Client.Id.ToString(), agent.Client.Name);
        var user = scope.ServiceProvider.GetRequiredService<CurrentUser>();
        user.SetClient(agent.Client, agent.Role);
        var tool = agent.Tools(user).FirstOrDefault(t => t.Name == action.Tool && t.Name != McpTools.ActionStatusTool);
        if (tool is null)
        {
            return ActionResult.Failed("tool-not-available", $"The tool '{action.Tool}' is not turned on for the AI agent, or its role lacks the permission.");
        }

        var args = new JsonObject();
        foreach (var (key, value) in inputs)
        {
            args[key] = value;
        }

        var properties = tool.InputSchema["properties"] as JsonObject ?? [];
        foreach (var (name, of) in PersonArguments)
        {
            if (properties.ContainsKey(name))
            {
                args[name] = person is null ? null : of(person);
            }
        }

        // The person's own tickets only: nobody acts on someone else's ticket through the virtual agent.
        var scopedDb = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        Guid? ticketId = null;
        foreach (var name in TicketArguments.Where(n => args[n] is JsonValue))
        {
            var given = args[name]!.GetValue<string>().Trim();
            var givenId = Guid.TryParse(given, out var parsed) ? parsed : Guid.Empty;
            var ticket = person is null ? null : await scopedDb.Tickets.AsNoTracking()
                .Where(t => t.RequesterId == person.Id && (t.Number == given || t.Id == givenId))
                .Select(t => new { t.Id, t.Number }).FirstOrDefaultAsync(cancellationToken);
            if (ticket is null)
            {
                return ActionResult.Failed("not-your-ticket", "The ticket named is not one of the person's own.");
            }

            ticketId = ticket.Id;
        }

        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var context = new McpToolContext(scope.ServiceProvider, http, user, cancellationToken);
        using var json = JsonDocument.Parse(args.ToJsonString());
        if (tool.Prepare is not null && (await tool.Prepare(context, json.RootElement)).Problem is { } problem)
        {
            return ActionResult.Failed(problem.Code ?? "refused", problem.Message ?? "Refused.");
        }

        var result = await tool.Run(context, json.RootElement);
        if (!result.Succeeded)
        {
            return ActionResult.Failed(result.Code!, result.Message ?? result.Code!);
        }

        var number = result.Data?["number"] is JsonValue n ? n.ToString() : null;
        if (ticketId is null && result.Data?["id"] is JsonValue idValue && Guid.TryParse(idValue.ToString(), out var madeId))
        {
            ticketId = madeId;
        }

        return new ActionResult(true, number, TicketId: ticketId);
    }

    // A tool of a customer's MCP server (E6), with the inputs as its arguments.
    private async Task<ActionResult> McpToolAsync(
        VirtualAgentAction action, McpAction record, UserAccount? person, IReadOnlyDictionary<string, string> inputs, UserAccount? approver, CancellationToken cancellationToken)
    {
        if (action.McpServerId is not { } serverId || action.Tool is not { } name)
        {
            return ActionResult.Failed("not-set-up", "The action names no MCP server tool.");
        }

        await using var scope = Scope(action, record, person, approver, out _);
        var runner = scope.ServiceProvider.GetRequiredService<IAiToolRunner>();
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(inputs));
        var step = await runner.CallApprovedAsync(new AiToolCall(serverId, name, json.RootElement.Clone()), cancellationToken);
        if (step.ErrorCode is { } error || step.Result is not { IsError: false } answer)
        {
            return ActionResult.Failed(step.ErrorCode ?? "tool-error", step.Result?.Text ?? "The tool answered with an error.");
        }

        return new ActionResult(true, null, Message: AiText(answer.Text));
    }

    // An operation of an E7 REST connector, with the person's values (requester.*) as its placeholders.
    private async Task<ActionResult> ConnectorAsync(VirtualAgentAction action, McpAction record, UserAccount? person, UserAccount? approver, CancellationToken cancellationToken)
    {
        var connector = action.ConnectorId is { } id ? await db.Connectors.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken) : null;
        var settings = connector is null ? null : ConnectorSettings.Read(connector.Settings).Rest;
        var operation = settings?.Operations.FirstOrDefault(o => o.Key == action.Operation);
        if (connector is not { Active: true, Kind: ConnectorKind.Rest } || settings is null || operation is null)
        {
            return ActionResult.Failed("connector-unavailable", "The REST connector or its operation is not available.");
        }

        await using var scope = Scope(action, record, person, approver, out _);
        var rest = scope.ServiceProvider.GetRequiredService<RestRunner>();
        var credential = await ConnectorSecrets.ReadAsync(scope.ServiceProvider.GetRequiredService<ISecretProtector>(), connector, cancellationToken);
        var values = await rest.ValuesAsync(connector.Id, null, cancellationToken);
        foreach (var key in values.Keys.ToList())
        {
            values[key] = key == "tenant.name" ? values[key] : null;
        }

        values["requester.name"] = person?.DisplayName;
        values["requester.email"] = person?.Email;
        values["requester.phone"] = person?.Phone;
        values["requester.employeeId"] = person?.EmployeeId;
        var log = new ExchangeLog();
        var outcome = await rest.RunAsync(connector, settings, credential, operation, values, log, cancellationToken);
        var scopedDb = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        foreach (var exchange in log.Exchanges)
        {
            var url = new Uri(exchange.Url);
            scopedDb.IntegrationLog.Add(new IntegrationLogEntry
            {
                TenantId = connector.TenantId,
                OccurredAt = time.GetUtcNow(),
                Direction = IntegrationDirection.Outgoing,
                EventType = $"connector.rest.{operation.Key}",
                Method = exchange.Method,
                Target = Cut(url.GetLeftPart(UriPartial.Path) + PersonalDataMasker.MaskQueryString(url.Query), IntegrationLogEntry.TargetMaxLength),
                StatusCode = exchange.Status,
                DurationMs = exchange.DurationMs,
                RequestBody = PersonalDataMasker.MaskBody(exchange.RequestBody, exchange.RequestType ?? "application/json", IntegrationLogEntry.BodyMaxLength),
                ResponseBody = PersonalDataMasker.MaskBody(exchange.ResponseBody, exchange.ResponseType, IntegrationLogEntry.BodyMaxLength),
                Error = exchange.Error is null ? null : Cut(PersonalDataMasker.MaskText(exchange.Error), IntegrationLogEntry.ErrorMaxLength),
                CorrelationId = Activity.Current?.TraceId.ToString(),
            });
        }

        await scopedDb.SaveChangesAsync(cancellationToken);
        if (!outcome.Ok)
        {
            return ActionResult.Failed(outcome.Error?.Split(':')[0] ?? "refused", outcome.Error ?? $"The other system answered {outcome.Status}.");
        }

        var language = LanguageOf(person);
        var lines = operation.Results.Select(r => outcome.Results.GetValueOrDefault(r.Key) is { Length: > 0 } value
            ? $"{r.Name.Get(language) ?? r.Name.En ?? r.Name.Ar ?? r.Key}: {value}" : null).OfType<string>().ToList();
        return new ActionResult(true, lines.Count == 0 ? null : string.Join('\n', lines));
    }

    // An X1 script (trigger Action), with the inputs and the person's values it declares.
    private async Task<ActionResult> ScriptAsync(
        VirtualAgentAction action, McpAction record, UserAccount? person, IReadOnlyDictionary<string, string> inputs, UserAccount? approver, CancellationToken cancellationToken)
    {
        await using var scope = Scope(action, record, person, approver, out _);
        var scopedDb = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        var script = action.ScriptId is { } id ? await scopedDb.Scripts.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) : null;
        var version = script is { Active: true, CurrentVersionId: { } current } ? await scopedDb.ScriptVersions.FirstOrDefaultAsync(v => v.Id == current, cancellationToken) : null;
        if (script is null || version is null)
        {
            return ActionResult.Failed("script-unavailable", "The script is switched off or has no approved version.");
        }

        var fields = ScriptDocuments.ReadFields(version.Inputs);
        var input = new JsonObject();
        foreach (var field in fields)
        {
            if (inputs.TryGetValue(field.Key, out var given))
            {
                input[field.Key] = field.Type == ScriptFieldType.Number && decimal.TryParse(given, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : given;
            }
            else if (person is not null && PersonArguments.TryGetValue(field.Key, out var of) && of(person) is { } value)
            {
                input[field.Key] = value;
            }
        }

        if (ScriptDocuments.CheckInput(fields, input) is { Count: > 0 } problems)
        {
            return ActionResult.Failed("script-input", string.Join(' ', problems));
        }

        var run = new ScriptRun { TenantId = script.TenantId, ScriptId = script.Id, Trigger = ScriptRunTrigger.Action, RequestedById = person?.Id };
        scopedDb.ScriptRuns.Add(run);
        var execution = await scope.ServiceProvider.GetRequiredService<ScriptExecutor>().ExecuteAsync(run, script, version, input, queued: false, cancellationToken);
        if (!execution.Result.Succeeded)
        {
            return ActionResult.Failed(execution.Result.Code ?? "script-failed", execution.Result.Message ?? "The script failed.");
        }

        var outputs = ScriptDocuments.ReadFields(version.Outputs);
        var language = LanguageOf(person);
        var lines = outputs.Select(o => execution.Result.Output?[o.Key] is { } value && value.ToString() is { Length: > 0 } text
            ? $"{o.Label.Get(language) ?? o.Label.En ?? o.Label.Ar ?? o.Key}: {text}" : null).OfType<string>().ToList();
        return new ActionResult(true, lines.Count == 0 ? null : string.Join('\n', lines));
    }

    // A scope with the tenant, the virtual agent as audit actor on behalf of the person, and the action's record.
    private AsyncServiceScope Scope(VirtualAgentAction action, McpAction record, UserAccount? person, UserAccount? approver, out AuditContext audit)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(
            tenant.TenantId ?? throw new InvalidOperationException("Virtual agent actions need a tenant."), tenant.Slug!);
        // Task T1: within the person's client, also when a member of staff approves it.
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetClients(person?.ClientId is { } client ? ClientScope.Only(client) : tenant.Clients);
        audit = scope.ServiceProvider.GetRequiredService<AuditContext>();
        audit.SetActor(AuditActorType.AiAgent, ActorId, "Virtual agent");
        foreach (var (key, value) in caller.Metadata)
        {
            audit.SetMetadata(key, value);
        }

        audit.SetMetadata("correlationId", Activity.Current?.TraceId.ToString());
        audit.SetMetadata("virtualAgentAction", action.Key);
        audit.SetMetadata("mcpActionId", record.Id.ToString());
        audit.SetMetadata("onBehalfOf", person?.Id.ToString());
        audit.SetMetadata("onBehalfOfName", person is null ? null : person.DisplayName ?? person.Email);
        audit.SetMetadata("approvedBy", approver?.Id.ToString());
        audit.SetMetadata("approvedByName", approver is null ? null : approver.DisplayName ?? approver.Email);
        return scope;
    }

    private static string LanguageOf(UserAccount? person) => person?.PreferredLanguage is Data.Localization.LocalizedText.Arabic ? Data.Localization.LocalizedText.Arabic : Data.Localization.LocalizedText.English;

    private static string AiText(string text) => text.Length <= 500 ? text : string.Concat(text.AsSpan(0, 499), "…");

    private static string Cut(string value, int max) => value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}
