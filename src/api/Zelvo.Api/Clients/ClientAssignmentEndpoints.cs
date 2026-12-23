using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Catalog;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Knowledge;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Catalog;
using Zelvo.Data.Channels;
using Zelvo.Data.Clients;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Knowledge;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Search;

namespace Zelvo.Api.Clients;

/// <summary>
/// Which client a record or setting belongs to (task T1), the same for every kind: records carry
/// their client from the start and only show it here; people, sources, settings and items can be
/// given to a client by whoever manages that kind. Catalogs, services and articles of the
/// organisation can be offered to clients instead; integrations and webhooks name theirs.
/// </summary>
internal static class ClientAssignmentEndpoints
{
    /// <summary>A kind: its entity, and the permission to give it to a client (null: it never changes).</summary>
    internal sealed record Kind(Type Entity, string? Manage);

    public static IReadOnlyDictionary<string, Kind> Kinds { get; } = new Dictionary<string, Kind>(StringComparer.Ordinal)
    {
        ["ticket"] = new(typeof(Ticket), null),
        ["alert-group"] = new(typeof(Data.Events.AlertGroup), null),
        ["chat"] = new(typeof(ChatSession), null),
        ["problem-suggestion"] = new(typeof(Data.Problems.ProblemSuggestion), null),
        ["voice-theme"] = new(typeof(Data.Improvement.VoiceTheme), null),
        ["improvement"] = new(typeof(Data.Improvement.ImprovementItem), null),
        ["ai-action"] = new(typeof(Data.Mcp.McpAction), null),
        ["maintenance-window"] = new(typeof(Data.Events.MaintenanceWindow), null),
        ["change-blackout"] = new(typeof(Data.Changes.ChangeBlackout), null),
        ["report-schedule"] = new(typeof(Data.Reports.ReportSchedule), null),
        ["status-incident"] = new(typeof(Data.StatusPage.StatusIncident), null),

        ["user"] = new(typeof(UserAccount), Permissions.UsersManage),
        ["integration"] = new(typeof(ApiClient), Permissions.IntegrationsManage),
        ["webhook"] = new(typeof(WebhookSubscription), Permissions.IntegrationsManage),
        ["mailbox"] = new(typeof(Mailbox), Permissions.ChannelsManage),
        ["messaging-channel"] = new(typeof(MessagingChannel), Permissions.ChannelsManage),
        ["chat-widget"] = new(typeof(ChatWidget), Permissions.ChannelsManage),
        ["connector"] = new(typeof(Data.Connectors.Connector), Permissions.ConnectorsManage),
        ["monitoring-source"] = new(typeof(Data.Connectors.MonitoringSource), Permissions.ConnectorsManage),
        ["discovery-source"] = new(typeof(CiDiscoverySource), Permissions.CmdbDiscoveryManage),
        ["configuration-item"] = new(typeof(ConfigurationItem), Permissions.CmdbManage),
        ["asset-contract"] = new(typeof(AssetContract), Permissions.AssetsManage),
        ["software-license"] = new(typeof(SoftwareLicense), Permissions.AssetsManage),
        ["business-calendar"] = new(typeof(Data.Sla.BusinessCalendar), Permissions.SlaManage),
        ["customer-group"] = new(typeof(Data.Sla.CustomerGroup), Permissions.SlaManage),
        ["sla-policy"] = new(typeof(Data.Sla.SlaPolicy), Permissions.SlaManage),
        ["department"] = new(typeof(Data.Directory.Department), Permissions.DirectoryManage),
        ["location"] = new(typeof(Data.Directory.Location), Permissions.DirectoryManage),
        ["form-binding"] = new(typeof(Data.Forms.FormBinding), Permissions.FormsManage),
        ["catalog"] = new(typeof(ServiceCatalog), Permissions.CatalogManage),
        ["service"] = new(typeof(CatalogService), Permissions.CatalogManage),
        ["domain"] = new(typeof(Data.Branding.TenantDomain), Permissions.BrandingManage),
        ["article"] = new(typeof(KbArticle), Permissions.KnowledgePublish),
        ["status-component"] = new(typeof(Data.StatusPage.StatusComponent), Permissions.StatusPageManage),
    };

    public static RouteGroupBuilder MapClientAssignmentEndpoints(this RouteGroupBuilder group)
    {
        var routes = group.MapGroup("/client-assignments").WithTags("Clients").RequireTenant();
        routes.MapGet("/{kind}", ListAsync).WithName("ListClientAssignments")
            .WithSummary($"Which client each record belongs to (null: the organisation's own), for up to 200 ids of one kind; ids the caller may not see are left out. Kinds: {string.Join(", ", Kinds.Keys)}. Needs incidents.read.")
            .RequirePermission(Permissions.IncidentsRead).Produces<IReadOnlyList<ClientAssignmentResponse>>().ProducesValidationProblem();
        routes.MapPut("/{kind}/{id:guid}", SetAsync).WithName("SetClientAssignment")
            .WithSummary("Give a person, source, setting, item, catalog, service or article to a client, or back to the organisation; offer the organisation's catalogs, services and articles to every client or to chosen ones; or say which clients an integration or webhook works for. Tickets and other records never change client: moving a person moves nothing they already raised. Needs the kind's own manage permission and a client the caller serves; audited.")
            .RequirePerson().RequireAuthorization().Produces<ClientAssignmentResponse>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ListAsync(string kind, string? ids, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (!Kinds.TryGetValue(kind, out var known))
        {
            return KindProblem();
        }

        var wanted = new List<Guid>();
        foreach (var part in (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Guid.TryParse(part, out var id) || wanted.Count == 200)
            {
                return UserEndpoints.Validation("ids", "Send up to 200 ids, separated by commas.");
            }

            wanted.Add(id);
        }

        return TypedResults.Ok(await ReadAsync(db, known.Entity, wanted, cancellationToken));
    }

    internal static async Task<IResult> SetAsync(
        string kind, Guid id, SetClientAssignmentRequest request, ZelvoDbContext db, CurrentUser user, ISearchIndexer indexer, TenantSettingsStore settings,
        CancellationToken cancellationToken)
    {
        if (!Kinds.TryGetValue(kind, out var known) || known.Manage is null)
        {
            return KindProblem();
        }

        if (!user.Has(known.Manage))
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", $"This needs {known.Manage}.");
        }

        var record = await db.FindAsync(known.Entity, [id], cancellationToken);
        if (record is null)
        {
            return ApiProblem.Create(StatusCodes.Status404NotFound, "not-found", "There is no such record.");
        }

        var named = (request.OfferedTo ?? []).Concat(request.ClientIds ?? []).Concat(request.ClientId is { } one ? [one] : []).Distinct().ToList();
        if (await db.Clients.CountAsync(c => named.Contains(c.Id), cancellationToken) != named.Count)
        {
            return UserEndpoints.Validation("clientId", "Choose clients you serve.");
        }

        switch (record)
        {
            case ApiClient or WebhookSubscription:
                var access = request.Access ?? ClientAccessMode.Own;
                var listed = access == ClientAccessMode.Listed ? (request.ClientIds ?? []).Distinct().ToArray() : [];
                if (access == ClientAccessMode.Listed && listed.Length == 0)
                {
                    return UserEndpoints.Validation("clientIds", "Choose at least one client.");
                }

                if (record is ApiClient integration)
                {
                    (integration.ClientAccess, integration.ClientIds) = (access, listed);
                }
                else if (record is WebhookSubscription webhook)
                {
                    (webhook.ClientAccess, webhook.ClientIds) = (access, listed);
                }

                break;
            case Mailbox mailbox:
                mailbox.ServedClientId = request.ClientId;
                break;
            case UserAccount person:
                if (await MovePersonAsync(db, user, person, request.ClientId, cancellationToken) is { } refused)
                {
                    return refused;
                }

                break;
            case Data.Connectors.Connector connector when connector.ClientId != request.ClientId:
                // Task T2: a directory's sign-in is set up in Keycloak under its client's name.
                var signIn = Zelvo.Connectors.ConnectorSettings.Read(connector.Settings);
                if (signIn.Entra?.SignIn == true || signIn.Ldap?.SignIn == true)
                {
                    return ApiProblem.Create(StatusCodes.Status409Conflict, "connector-signs-in", "Turn off sign-in through this directory first.");
                }

                connector.ClientId = request.ClientId;
                break;
            case ConfigurationItem item:
                if (item.ClientId != request.ClientId && await LinkedElsewhereAsync(db, id, request.ClientId, cancellationToken))
                {
                    return ApiProblem.Create(StatusCodes.Status409Conflict, "item-in-use", "The item is on another client's tickets, or related to another client's items.");
                }

                item.ClientId = request.ClientId;
                item.UpdatedAt = DateTimeOffset.UtcNow;
                indexer.Upsert(CmdbSearch.Document(item, await CiClassIndex.LoadAsync(db, cancellationToken), await CmdbSearch.ReaderRolesAsync(db, cancellationToken)));
                break;
            case ServiceCatalog catalog:
                (catalog.ClientId, catalog.OfferedTo) = (request.ClientId, Offered(request));
                break;
            case CatalogService service:
                (service.ClientId, service.OfferedTo) = (request.ClientId, Offered(request));
                await CatalogSearch.IndexAsync(db, indexer, service, cancellationToken);
                break;
            case KbArticle article:
                (article.ClientId, article.OfferedTo) = (request.ClientId, Offered(request));
                await KnowledgeSearch.IndexAsync(db, indexer, await KnowledgeSearch.AudienceAsync(db, settings, cancellationToken), article, cancellationToken);
                break;
            case IClientOwned owned:
                owned.ClientId = request.ClientId;
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok((await ReadAsync(db, known.Entity, [id], cancellationToken)).FirstOrDefault()
            ?? new ClientAssignmentResponse(id, request.ClientId, null, null, null));
    }

    // Offered only while the row is the organisation's own: null keeps it to the organisation, an empty list means every client.
    private static List<Guid>? Offered(SetClientAssignmentRequest request) =>
        request.ClientId is null && request.OfferedTo is { } to ? [.. to.Distinct()] : null;

    /// <summary>
    /// Moves a person to a client or back (decision 2: a requester belongs to one client). Staff
    /// work for the organisation, so people with a staff role are refused. What they raised stays
    /// where it is; what ties them to the client they leave is undone.
    /// </summary>
    private static async Task<IResult?> MovePersonAsync(ZelvoDbContext db, CurrentUser user, UserAccount person, Guid? clientId, CancellationToken cancellationToken)
    {
        if (person.ClientId == clientId)
        {
            return null;
        }

        await db.Entry(person).Collection(u => u.Roles).Query().Include(r => r.Role!).ThenInclude(r => r.Permissions).LoadAsync(cancellationToken);
        if (clientId is not null && (person.Id == user.Account?.Id || person.Roles.Any(r => r.Role!.Permissions.Any(p => !PermissionCatalog.ForClientPeople.Contains(p.Permission)))))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "person-is-staff", "This person has a staff role. Take it away before giving them to a client; staff get access under Client access.");
        }

        var foreign = await db.CustomerGroupMembers.Where(m => m.UserId == person.Id && db.CustomerGroups.Any(g => g.Id == m.GroupId && g.ClientId != null && g.ClientId != clientId)).ToListAsync(cancellationToken);
        db.CustomerGroupMembers.RemoveRange(foreign);
        db.ClientAccess.RemoveRange(await db.ClientAccess.Where(a => a.UserId == person.Id).ToListAsync(cancellationToken));
        db.SupportGroupMembers.RemoveRange(await db.SupportGroupMembers.Where(m => m.UserId == person.Id).ToListAsync(cancellationToken));
        if (person.DepartmentId is { } department && await db.Departments.AnyAsync(d => d.Id == department && d.ClientId != null && d.ClientId != clientId, cancellationToken))
        {
            person.DepartmentId = null;
        }

        if (person.LocationId is { } location && await db.Locations.AnyAsync(l => l.Id == location && l.ClientId != null && l.ClientId != clientId, cancellationToken))
        {
            person.LocationId = null;
        }

        if (person.ManagerId is { } manager && await db.Users.AnyAsync(u => u.Id == manager && u.ClientId != clientId, cancellationToken))
        {
            person.ManagerId = null;
        }

        person.ClientId = clientId;
        person.UpdatedAt = DateTimeOffset.UtcNow;
        return null;
    }

    private static async Task<bool> LinkedElsewhereAsync(ZelvoDbContext db, Guid item, Guid? clientId, CancellationToken cancellationToken) =>
        await db.TicketConfigurationItems.AnyAsync(l => l.ConfigurationItemId == item && db.Tickets.Any(t => t.Id == l.TicketId && t.ClientId != clientId), cancellationToken)
        || (clientId is not null && await db.CiRelationships.AnyAsync(r =>
            (r.SourceId == item && db.ConfigurationItems.Any(i => i.Id == r.TargetCiId && i.ClientId != null && i.ClientId != clientId))
            || (r.TargetCiId == item && db.ConfigurationItems.Any(i => i.Id == r.SourceId && i.ClientId != null && i.ClientId != clientId)), cancellationToken));

    private static async Task<List<ClientAssignmentResponse>> ReadAsync(ZelvoDbContext db, Type entity, List<Guid> ids, CancellationToken cancellationToken)
    {
        if (entity == typeof(ApiClient))
        {
            return await db.ApiClients.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new ClientAssignmentResponse(c.Id, null, null, c.ClientAccess, c.ClientIds)).ToListAsync(cancellationToken);
        }

        if (entity == typeof(WebhookSubscription))
        {
            return await db.WebhookSubscriptions.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new ClientAssignmentResponse(c.Id, null, null, c.ClientAccess, c.ClientIds)).ToListAsync(cancellationToken);
        }

        if (entity == typeof(Mailbox))
        {
            return await db.Mailboxes.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new ClientAssignmentResponse(c.Id, c.ServedClientId, null, null, null)).ToListAsync(cancellationToken);
        }

        // The table and column names come from the model, never from the caller.
        var table = db.Model.FindEntityType(entity)!.GetTableName()!;
        var offered = entity == typeof(ServiceCatalog) || entity == typeof(CatalogService) || entity == typeof(KbArticle) ? "offered_to" : "NULL::uuid[]";
#pragma warning disable EF1002 // Only names of the model.
        var rows = await db.Database.SqlQueryRaw<Row>($"SELECT id, client_id, {offered} AS offered_to FROM \"{table}\" WHERE id = ANY({{0}})", ids.ToArray())
            .ToListAsync(cancellationToken);
#pragma warning restore EF1002
        return [.. rows.Select(r => new ClientAssignmentResponse(r.Id, r.ClientId, r.OfferedTo, null, null))];
    }

    private sealed record Row(Guid Id, Guid? ClientId, Guid[]? OfferedTo);

    private static IResult KindProblem() => ApiProblem.Create(StatusCodes.Status404NotFound, "kind-not-found", "Records of this kind cannot be given to a client.");
}

/// <summary>Whose a record is.</summary>
/// <param name="Id">The record.</param>
/// <param name="ClientId">Its client; null for the organisation's own.</param>
/// <param name="OfferedTo">Catalogs, services and articles of the organisation: null when no client sees them, empty for every client, else the clients they are offered to.</param>
/// <param name="Access">Integrations and webhooks: the organisation's own records, every client or the listed ones.</param>
/// <param name="ClientIds">The clients of <c>Listed</c>.</param>
internal sealed record ClientAssignmentResponse(Guid Id, Guid? ClientId, IReadOnlyList<Guid>? OfferedTo, ClientAccessMode? Access, IReadOnlyList<Guid>? ClientIds);

/// <summary>Whose a record should be.</summary>
public sealed class SetClientAssignmentRequest
{
    /// <summary>The client; null for the organisation's own.</summary>
    public Guid? ClientId { get; init; }

    /// <summary>Catalogs, services and articles of the organisation: left out for no client, empty for every client, else the clients they are offered to.</summary>
    [MaxLength(1000)]
    public IReadOnlyList<Guid>? OfferedTo { get; init; }

    /// <summary>Integrations and webhooks: which records they work with.</summary>
    [EnumDataType(typeof(ClientAccessMode))]
    public ClientAccessMode? Access { get; init; }

    /// <summary>The clients of <c>Listed</c>.</summary>
    [MaxLength(1000)]
    public IReadOnlyList<Guid>? ClientIds { get; init; }
}
