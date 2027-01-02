using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Connectors;
using Zelvo.Api.Mcp;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Tenancy;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Connectors;
using Zelvo.Data.Localization;
using Zelvo.Data.Mcp;
using Zelvo.Scripts;

namespace Zelvo.Api.Conversations;

/// <summary>
/// Settings → AI → Virtual agent actions (module 23, task V2; decision 15): the actions the virtual
/// agent may perform, listed by administrators (<c>ai.manage</c>). Changes are audited (the entity is
/// audited field by field).
/// </summary>
internal static partial class VirtualAgentActionEndpoints
{
    public static RouteGroupBuilder MapVirtualAgentActionEndpoints(this RouteGroupBuilder group)
    {
        var actions = group.MapGroup("/ai/virtual-agent/actions").WithTags("AI").RequireTenant();
        actions.MapGet("/", ListAsync)
            .WithName("ListVirtualAgentActions")
            .WithSummary("The actions the virtual agent may perform (task V2): what carries each out, what it asks for, who may ask, whether it needs proof of identity and who approves it. Needs ai.manage.")
            .RequirePermission(Permissions.AiManage)
            .Produces<IReadOnlyList<VirtualAgentActionResponse>>();
        actions.MapGet("/choices", ChoicesAsync)
            .WithName("GetVirtualAgentActionChoices")
            .WithSummary("What actions can name: AI agents with their Zelvo tools, customers' MCP servers with their turned-on tools, REST connectors with their operations, scripts with an approved version, roles and customer groups. Needs ai.manage.")
            .RequirePermission(Permissions.AiManage)
            .Produces<VirtualAgentActionChoices>();
        actions.MapPost("/", CreateAsync)
            .WithName("CreateVirtualAgentAction")
            .WithSummary("Adds an action. Zelvo tools run as the named AI agent (its tool must be on) and only on the person's own tickets; requesterEmail, personEmail, personName, personPhone and personEmployeeId are filled from the person, never typed. Needs ai.manage; audited.")
            .RequirePermission(Permissions.AiManage)
            .Produces<VirtualAgentActionResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();
        actions.MapPatch("/{id:guid}", UpdateAsync)
            .WithName("UpdateVirtualAgentAction")
            .WithSummary("Changes an action; values left out stay; the key never changes. Needs ai.manage; audited.")
            .RequirePermission(Permissions.AiManage)
            .Produces<VirtualAgentActionResponse>()
            .ProducesValidationProblem();
        actions.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteVirtualAgentAction")
            .WithSummary("Removes an action that never ran; one that did is switched off instead (409 action-in-use). Needs ai.manage; audited.")
            .RequirePermission(Permissions.AiManage)
            .Produces(StatusCodes.Status204NoContent);
        group.MapPost("/assistant/verify", ProveAsync)
            .WithName("ProveVirtualAgentIdentity")
            .WithTags("AI")
            .RequireTenant()
            .RequirePerson()
            .WithSummary("Task M4: the person opened the one-time sign-in link the virtual agent sent in a WhatsApp, SMS or Teams conversation for a sensitive action, and signed in. When they are the conversation's person and the link is current (10 minutes, once), their identity is proven and the action goes on in the conversation; otherwise 404 link-not-valid, or 403 link-other-person (the link is then used up). Signed-in people only; audited.")
            .Produces<ProveIdentityResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return group;
    }

    internal static async Task<IResult> ProveAsync(
        ProveIdentityRequest request, ConversationFlows flows, VirtualAgentConversations conversations, CancellationToken cancellationToken) =>
        await flows.ProveByLinkAsync(conversations, request.Token, cancellationToken) switch
        {
            LinkProof.Proven => TypedResults.Ok(new ProveIdentityResponse(true)),
            LinkProof.OtherPerson => ApiProblem.Create(StatusCodes.Status403Forbidden, "link-other-person",
                "This link was sent to someone else. Sign in with the account the conversation belongs to, or ask for the action again."),
            _ => ApiProblem.Create(StatusCodes.Status404NotFound, "link-not-valid", "The link was used, has expired or does not exist. Ask for the action again in the conversation."),
        };

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok((await db.VirtualAgentActions.AsNoTracking().OrderBy(a => a.Key).ToListAsync(cancellationToken)).Select(VirtualAgentActionResponse.From).ToList());

    internal static async Task<IResult> ChoicesAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var agents = await db.McpAgents.AsNoTracking().Join(db.ApiClients.AsNoTracking(), a => a.ApiClientId, c => c.Id, (a, c) => new { a.ApiClientId, c.Name, a.Tools })
            .OrderBy(a => a.Name).ToListAsync(cancellationToken);
        var servers = await db.McpServers.AsNoTracking().Where(s => s.Status == McpServerStatus.Active).OrderBy(s => s.Name).ToListAsync(cancellationToken);
        var connectors = await db.Connectors.AsNoTracking().Where(c => c.Kind == ConnectorKind.Rest).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var scripts = await db.Scripts.AsNoTracking().Where(s => s.CurrentVersionId != null).OrderBy(s => s.Key).ToListAsync(cancellationToken);
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Key).Select(r => new { r.Key, r.Name }).ToListAsync(cancellationToken);
        var groups = await db.CustomerGroups.AsNoTracking().Where(g => g.Active).OrderBy(g => g.CreatedAt).Select(g => new { g.Id, g.Name }).ToListAsync(cancellationToken);
        return TypedResults.Ok(new VirtualAgentActionChoices(
            [.. agents.Select(a => new ActionAgentChoice(a.ApiClientId, a.Name, [.. a.Tools.Where(t => t != McpTools.ActionStatusTool && McpTools.Find(t) is not null)]))],
            [.. servers.Select(s => new ActionServerChoice(s.Id, s.Name, [.. McpServerToolSetting.Read(s.Tools).Where(t => t.Enabled && !t.Missing).Select(t => t.Name)]))],
            [.. connectors.Select(c => new ActionConnectorChoice(c.Id, c.Name, c.Active,
                [.. (ConnectorSettings.Read(c.Settings).Rest?.Operations ?? []).Select(o => new RestOperationSummary(o.Key, LocalizedTextDto.From(o.Name)))]))],
            [.. scripts.Select(s => new ActionScriptChoice(s.Id, s.Key, LocalizedTextDto.From(s.Name), s.Active))],
            [.. roles.Select(r => new ActionRoleChoice(r.Key, LocalizedTextDto.From(r.Name)))],
            [.. groups.Select(g => new NamedRef(g.Id, LocalizedTextDto.From(g.Name)))]));
    }

    internal static async Task<IResult> CreateAsync(VirtualAgentActionRequest request, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (request.Key is not { } key || !KeyPattern().IsMatch(key))
        {
            return UserEndpoints.Validation("key", "Use 2–40 lower-case letters, digits and underscores, starting with a letter.");
        }

        if (await db.VirtualAgentActions.AnyAsync(a => a.Key == key, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "key-taken", "Another action has this key.");
        }

        if (await db.VirtualAgentActions.CountAsync(cancellationToken) >= VirtualAgentAction.MaxPerTenant)
        {
            return UserEndpoints.Validation("key", $"At most {VirtualAgentAction.MaxPerTenant} actions.");
        }

        var action = new VirtualAgentAction { Key = key, Name = new LocalizedText(null, null), Kind = request.Kind ?? VirtualAgentActionKind.ZelvoTool };
        if (await ApplyAsync(action, request, db, creating: true, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.VirtualAgentActions.Add(action);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/ai/virtual-agent/actions/{action.Id}", VirtualAgentActionResponse.From(action));
    }

    internal static async Task<IResult> UpdateAsync(Guid id, VirtualAgentActionRequest request, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var action = await db.VirtualAgentActions.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (action is null)
        {
            return NotFound();
        }

        if (request.Key is { } key && key != action.Key)
        {
            return UserEndpoints.Validation("key", "The key never changes.");
        }

        if (await ApplyAsync(action, request, db, creating: false, cancellationToken) is { } problem)
        {
            return problem;
        }

        action.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(VirtualAgentActionResponse.From(action));
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var action = await db.VirtualAgentActions.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (action is null)
        {
            return NotFound();
        }

        if (await db.McpActions.AnyAsync(a => a.VirtualAgentActionId == id, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "action-in-use", "The action has run; switch it off instead.");
        }

        db.VirtualAgentActions.Remove(action);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult?> ApplyAsync(VirtualAgentAction action, VirtualAgentActionRequest request, ZelvoDbContext db, bool creating, CancellationToken cancellationToken)
    {
        if (request.Name is { } name)
        {
            action.Name = name.ToValue();
        }

        if (!action.Name.HasAnyValue || action.Name.En?.Length > VirtualAgentAction.NameMaxLength || action.Name.Ar?.Length > VirtualAgentAction.NameMaxLength)
        {
            return UserEndpoints.Validation("name", $"Name the action in English or Arabic (at most {VirtualAgentAction.NameMaxLength} characters).");
        }

        if (request.Description is { } description)
        {
            action.Description = description.ToValue();
        }

        if (action.Description.En?.Length > VirtualAgentAction.DescriptionMaxLength || action.Description.Ar?.Length > VirtualAgentAction.DescriptionMaxLength)
        {
            return UserEndpoints.Validation("description", $"Describe it in at most {VirtualAgentAction.DescriptionMaxLength} characters per language.");
        }

        if (request.Kind is { } kind)
        {
            action.Kind = kind;
        }

        action.Tool = request.Tool ?? (creating ? null : action.Tool);
        action.AgentClientId = request.AgentClientId ?? (creating ? null : action.AgentClientId);
        action.McpServerId = request.McpServerId ?? (creating ? null : action.McpServerId);
        action.ConnectorId = request.ConnectorId ?? (creating ? null : action.ConnectorId);
        action.Operation = request.Operation ?? (creating ? null : action.Operation);
        action.ScriptId = request.ScriptId ?? (creating ? null : action.ScriptId);
        if (await TargetProblemAsync(action, db, cancellationToken) is { } target)
        {
            return UserEndpoints.Validation(target.Field, target.Message);
        }

        if (request.Inputs is { } inputs)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (inputs.Count > VirtualAgentAction.MaxInputs)
            {
                return UserEndpoints.Validation("inputs", $"At most {VirtualAgentAction.MaxInputs} inputs.");
            }

            foreach (var input in inputs)
            {
                if (input.Key is not { } inputKey || !InputKeyPattern().IsMatch(inputKey) || !keys.Add(inputKey) || VirtualAgentActions.PersonArguments.ContainsKey(inputKey))
                {
                    return UserEndpoints.Validation("inputs", $"'{input.Key}' is not an input key: a letter, then letters, digits or underscores, each once; the person's own values are filled by Zelvo.");
                }

                if (input.Label is null || !input.Label.ToValue().HasAnyValue || input.MaxLength is < 1 or > 2000)
                {
                    return UserEndpoints.Validation("inputs", $"Give '{inputKey}' a question in English or Arabic and a longest answer of 1–2000 characters.");
                }
            }

            action.Inputs = VirtualAgentActions.WriteInputs(inputs.Select(i => new VirtualAgentActionInput(i.Key!, i.Label!.ToValue(), i.Required ?? true, i.MaxLength ?? 200)));
        }

        if (request.RoleKeys is { } roles)
        {
            var known = await db.Roles.AsNoTracking().Where(r => roles.Contains(r.Key)).Select(r => r.Key).ToListAsync(cancellationToken);
            if (known.Count != roles.Distinct(StringComparer.Ordinal).Count())
            {
                return UserEndpoints.Validation("roleKeys", "Choose roles of the organisation.");
            }

            action.RoleKeys = [.. roles.Distinct(StringComparer.Ordinal)];
        }

        if (request.CustomerGroupIds is { } groups)
        {
            var distinct = groups.Distinct().ToList();
            if (await db.CustomerGroups.CountAsync(g => distinct.Contains(g.Id), cancellationToken) != distinct.Count)
            {
                return UserEndpoints.Validation("customerGroupIds", "Choose customer groups of the organisation.");
            }

            action.CustomerGroupIds = [.. distinct];
        }

        action.SignedInOnly = request.SignedInOnly ?? action.SignedInOnly;
        action.Sensitive = request.Sensitive ?? action.Sensitive;
        action.Approval = request.Approval ?? action.Approval;
        action.Active = request.Active ?? action.Active;
        if (action.Sensitive && !action.SignedInOnly)
        {
            return UserEndpoints.Validation("signedInOnly", "Sensitive actions are for known people only.");
        }

        return null;
    }

    // What carries the action out must exist and be usable.
    private static async Task<(string Field, string Message)?> TargetProblemAsync(VirtualAgentAction action, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        switch (action.Kind)
        {
            case VirtualAgentActionKind.ZelvoTool:
            {
                if (action.Tool is not { } tool || McpTools.Find(tool) is null || tool == McpTools.ActionStatusTool)
                {
                    return ("tool", "Choose a tool of Zelvo's MCP server.");
                }

                var agent = action.AgentClientId is { } client ? await db.McpAgents.AsNoTracking().FirstOrDefaultAsync(a => a.ApiClientId == client, cancellationToken) : null;
                return agent is null ? ("agentClientId", "Choose the AI agent the tool runs as (Settings → AI → MCP server).")
                    : agent.Tools.Contains(tool, StringComparer.Ordinal) ? null : ("tool", "Turn the tool on for that AI agent first.");
            }

            case VirtualAgentActionKind.McpTool:
            {
                var server = action.McpServerId is { } id ? await db.McpServers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken) : null;
                return server is null ? ("mcpServerId", "Choose one of the organisation's MCP servers.")
                    : McpServerToolSetting.Read(server.Tools).Any(t => t.Name == action.Tool && t.Enabled) ? null : ("tool", "Choose a tool that is turned on for the server.");
            }

            case VirtualAgentActionKind.Connector:
            {
                var connector = action.ConnectorId is { } id ? await db.Connectors.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.Kind == ConnectorKind.Rest, cancellationToken) : null;
                return connector is null ? ("connectorId", "Choose one of the organisation's REST connectors.")
                    : (ConnectorSettings.Read(connector.Settings).Rest?.Operations ?? []).FirstOrDefault(o => o.Key == action.Operation) is not { } operation
                        ? ("operation", "Choose one of the connector's operations.")
                        // Task R1: only runbook steps have inputs to give.
                        : RestSettings.InputsOf(operation).Count > 0 ? ("operation", "This operation takes inputs that only a runbook gives.") : null;
            }

            default:
                return action.ScriptId is { } scriptId && await db.Scripts.AnyAsync(s => s.Id == scriptId, cancellationToken) ? null : ("scriptId", "Choose one of the organisation's scripts.");
        }
    }

    private static IResult NotFound() => ApiProblem.Create(StatusCodes.Status404NotFound, "action-not-found", "There is no such action.");

    [GeneratedRegex("^[a-z][a-z0-9_]{1,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex InputKeyPattern();
}

/// <summary>An input of an action in a request.</summary>
public sealed class VirtualAgentActionInputRequest
{
    /// <summary>The argument name.</summary>
    public string? Key { get; init; }

    /// <summary>The question in English and Arabic.</summary>
    public LocalizedTextInput? Label { get; init; }

    /// <summary>Whether it must be given (default true).</summary>
    public bool? Required { get; init; }

    /// <summary>Longest answer, 1–2000 (default 200).</summary>
    public int? MaxLength { get; init; }
}

/// <summary>A new virtual agent action, or changes to one.</summary>
public sealed class VirtualAgentActionRequest
{
    /// <summary>Unique key (lower case letters, digits, underscores); never changes.</summary>
    public string? Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>What it does (also what the model is told).</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>ZelvoTool, McpTool, Connector or Script.</summary>
    public VirtualAgentActionKind? Kind { get; init; }

    /// <summary>Zelvo tool or MCP tool name.</summary>
    public string? Tool { get; init; }

    /// <summary>Zelvo tool: the AI agent it runs as.</summary>
    public Guid? AgentClientId { get; init; }

    /// <summary>MCP tool: the server.</summary>
    public Guid? McpServerId { get; init; }

    /// <summary>Connector: the REST connector.</summary>
    public Guid? ConnectorId { get; init; }

    /// <summary>Connector: the operation key.</summary>
    public string? Operation { get; init; }

    /// <summary>Script: the script.</summary>
    public Guid? ScriptId { get; init; }

    /// <summary>What it asks the person for (at most 5).</summary>
    public IReadOnlyList<VirtualAgentActionInputRequest>? Inputs { get; init; }

    /// <summary>Roles whose holders may ask (empty: anyone).</summary>
    public IReadOnlyList<string>? RoleKeys { get; init; }

    /// <summary>Customer groups whose members may ask (empty: anyone).</summary>
    public IReadOnlyList<Guid>? CustomerGroupIds { get; init; }

    /// <summary>Only known people (default true).</summary>
    public bool? SignedInOnly { get; init; }

    /// <summary>Needs proof of identity on WhatsApp, SMS and Teams.</summary>
    public bool? Sensitive { get; init; }

    /// <summary>None, PersonConfirms (default) or StaffApproves.</summary>
    public VirtualAgentApproval? Approval { get; init; }

    /// <summary>Offered to people.</summary>
    public bool? Active { get; init; }
}

/// <summary>An action's input as administrators see it.</summary>
internal sealed record VirtualAgentActionInputResponse(string Key, LocalizedTextDto Label, bool Required, int MaxLength);

/// <summary>A virtual agent action as administrators see it.</summary>
internal sealed record VirtualAgentActionResponse(
    Guid Id, string Key, LocalizedTextDto Name, LocalizedTextDto Description, VirtualAgentActionKind Kind, string? Tool, Guid? AgentClientId, Guid? McpServerId,
    Guid? ConnectorId, string? Operation, Guid? ScriptId, IReadOnlyList<VirtualAgentActionInputResponse> Inputs, IReadOnlyList<string> RoleKeys,
    IReadOnlyList<Guid> CustomerGroupIds, bool SignedInOnly, bool Sensitive, VirtualAgentApproval Approval, bool Active, string ApproverPermission, DateTimeOffset UpdatedAt)
{
    public static VirtualAgentActionResponse From(VirtualAgentAction a) => new(
        a.Id, a.Key, LocalizedTextDto.From(a.Name), LocalizedTextDto.From(a.Description), a.Kind, a.Tool, a.AgentClientId, a.McpServerId, a.ConnectorId, a.Operation, a.ScriptId,
        [.. VirtualAgentActions.InputsOf(a).Select(i => new VirtualAgentActionInputResponse(i.Key, LocalizedTextDto.From(i.Label), i.Required, i.MaxLength))],
        a.RoleKeys, a.CustomerGroupIds, a.SignedInOnly, a.Sensitive, a.Approval, a.Active, VirtualAgentActions.ApproverPermission(a), a.UpdatedAt);
}

/// <summary>An AI agent and its Zelvo tools.</summary>
internal sealed record ActionAgentChoice(Guid ClientId, string Name, IReadOnlyList<string> Tools);

/// <summary>A customer's MCP server and its turned-on tools.</summary>
internal sealed record ActionServerChoice(Guid Id, string Name, IReadOnlyList<string> Tools);

/// <summary>A REST connector and its operations.</summary>
internal sealed record ActionConnectorChoice(Guid Id, string Name, bool Active, IReadOnlyList<RestOperationSummary> Operations);

/// <summary>A script with an approved version.</summary>
internal sealed record ActionScriptChoice(Guid Id, string Key, LocalizedTextDto Name, bool Active);

/// <summary>A role.</summary>
internal sealed record ActionRoleChoice(string Key, LocalizedTextDto Name);

/// <summary>What actions can name.</summary>
internal sealed record VirtualAgentActionChoices(
    IReadOnlyList<ActionAgentChoice> Agents, IReadOnlyList<ActionServerChoice> Servers, IReadOnlyList<ActionConnectorChoice> Connectors,
    IReadOnlyList<ActionScriptChoice> Scripts, IReadOnlyList<ActionRoleChoice> Roles, IReadOnlyList<NamedRef> CustomerGroups);

/// <summary>Task M4: the token of a one-time sign-in link (from the link's fragment, never its query).</summary>
internal sealed record ProveIdentityRequest(string? Token);

/// <summary>Task M4: the identity was proven; the conversation goes on.</summary>
internal sealed record ProveIdentityResponse(bool Proven);
