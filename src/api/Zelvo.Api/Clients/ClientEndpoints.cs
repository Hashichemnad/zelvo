using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Licensing;

namespace Zelvo.Api.Clients;

/// <summary>Whether the tenant serves clients (Settings → Client mode).</summary>
/// <param name="Enabled">On: clients can be added.</param>
internal sealed record ClientModeValue(bool Enabled);

/// <summary>Multi-client mode's tenant setting (task T1, decision 1 of the Phase 4 plan: off by default).</summary>
internal static class ClientSettings
{
    public static SettingDefinition<ClientModeValue> Mode { get; } = new("clients.mode", new ClientModeValue(false), Permissions.ClientsManage);
}

/// <summary>
/// Multi-client (MSP) mode (module 30, task T1): client mode, the clients served, and which staff
/// and groups serve them. Row-level security keeps each client's records apart; these endpoints
/// only say who belongs where.
/// </summary>
internal static class ClientEndpoints
{
    public static RouteGroupBuilder MapClientEndpoints(this RouteGroupBuilder group)
    {
        var mode = group.MapGroup("/settings/client-mode").WithTags("Clients").RequireTenant();
        mode.MapGet("/", ModeAsync).WithName("GetClientMode")
            .WithSummary("Settings → Client mode: whether this organisation serves clients, how many are active and how many the license allows. Needs clients.manage.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientModeResponse>();
        mode.MapPut("/", SetModeAsync).WithName("SetClientMode")
            .WithSummary("Turn client mode on or off. 409 clients-exist while there are clients: it cannot be turned off then. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientModeResponse>().ProducesValidationProblem();

        var clients = group.MapGroup("/clients").WithTags("Clients").RequireTenant();
        clients.MapGet("/", ListAsync).WithName("ListClients")
            .WithSummary("The clients the caller serves, by English name: the client switcher and Service desk → Clients. Tenant administrators see all. Needs incidents.read.")
            .RequirePermission(Permissions.IncidentsRead).Produces<IReadOnlyList<ClientResponse>>();
        clients.MapGet("/{id:guid}", GetAsync).WithName("GetClient")
            .WithSummary("One client the caller serves, with its open tickets and people counted, and who serves it. Needs incidents.read.")
            .RequirePermission(Permissions.IncidentsRead).Produces<ClientDetailResponse>();
        clients.MapPost("/", CreateAsync).WithName("CreateClient")
            .WithSummary("Add a client. Refused while client mode is off (409 client-mode-off) and beyond the clients the license allows (409 client-limit). Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        clients.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateClient")
            .WithSummary("Change a client's name, email domains, or whether it is active (only what is sent; the key never changes). The people of an inactive client cannot sign in; its records stay for staff. If-Match is checked. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientResponse>().ProducesValidationProblem();
        clients.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteClient")
            .WithSummary("Delete a client that has no people, records or settings (409 client-in-use otherwise; make it inactive instead). Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces(StatusCodes.Status204NoContent);
        clients.MapPost("/{id:guid}/administrators", AddAdministratorAsync).WithName("AddClientAdministrator").RequirePerson()
            .WithSummary("Make a person the client's administrator (task T2): an existing person of the client, or a new one by email. The answer has a one-time setup link (72 hours) to give them, shown once; making it again stops the earlier link. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientAdministratorResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        clients.MapPost("/{id:guid}/export", ExportAsync).WithName("ExportClient").RequirePerson()
            .WithSummary("Everything a client may take along, as a ZIP (task T2): one JSON file per kind of record and the files; no secrets, internal notes or people of the organisation. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces(StatusCodes.Status200OK, contentType: "application/zip");
        clients.MapPost("/{id:guid}/erase", EraseAsync).WithName("EraseClient").RequirePerson()
            .WithSummary("Erase an inactive client with everything that is its own, after its key is typed again (task T2): records, files, settings, people and their sign-in, in one transaction. The audit log stays. 409 client-active, 409 client-referenced. Cannot be undone. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientErasedResponse>().ProducesValidationProblem();
        clients.MapPut("/{id:guid}/access", SetAccessAsync).WithName("SetClientAccess")
            .WithSummary("Who serves the client (Settings → Client access): the complete list of people and groups. A group's members serve the client, and only groups with access get its tickets. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<ClientDetailResponse>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ModeAsync(ZelvoDbContext db, TenantSettingsStore settings, ILicenseService licenses, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(ClientSettings.Mode, cancellationToken);
        var counts = await db.Clients.AsNoTracking().GroupBy(c => c.Active).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return TypedResults.Ok(new ClientModeResponse(value.Enabled, counts.Sum(c => c.Count), counts.Where(c => c.Key).Sum(c => c.Count), licenses.Current.MaxClients));
    }

    internal static async Task<IResult> SetModeAsync(
        SetClientModeRequest request, ZelvoDbContext db, TenantSettingsStore settings, ILicenseService licenses, CancellationToken cancellationToken)
    {
        if (request.Enabled == false && await db.Clients.AnyAsync(cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "clients-exist", "Client mode cannot be turned off while there are clients.");
        }

        await settings.SetAsync(ClientSettings.Mode, new ClientModeValue(request.Enabled!.Value), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ModeAsync(db, settings, licenses, cancellationToken);
    }

    internal static async Task<IResult> ListAsync(bool? includeInactive, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Clients.AsNoTracking().Where(c => includeInactive == true || c.Active).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.OrderBy(c => c.Name.En ?? c.Name.Ar, StringComparer.OrdinalIgnoreCase).Select(ClientResponse.From).ToList());
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        FormsCommon.SetETag(http, client.Version);
        return TypedResults.Ok(await DetailAsync(db, client, cancellationToken));
    }

    internal static async Task<IResult> CreateAsync(
        CreateClientRequest request, HttpContext http, ZelvoDbContext db, ITenantContext tenant, TenantSettingsStore settings, ILicenseService licenses,
        CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(ClientSettings.Mode, cancellationToken)).Enabled)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-mode-off", "Turn client mode on first (Settings → Client mode).");
        }

        var key = request.Key!.Trim();
        if (!ClientOrganisation.KeyPattern().IsMatch(key))
        {
            return UserEndpoints.Validation("key", "Use lower-case letters, digits and hyphens, up to 40 characters.");
        }

        if (Name(request.Name!) is not { } name)
        {
            return NameProblem();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(db, tenant, cancellationToken);
        if (await LimitProblemAsync(db, licenses, cancellationToken) is { } full)
        {
            return full;
        }

        if (await db.Clients.AnyAsync(c => c.Key == key, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-key-taken", "Another client has this key.");
        }

        var (domains, problem) = await DomainsAsync(db, request.EmailDomains ?? [], null, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var client = new ClientOrganisation { Key = key, Name = name, EmailDomains = domains };
        db.Clients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        tenant.HasClients = true;
        FormsCommon.SetETag(http, client.Version);
        return TypedResults.Created($"/api/v1/clients/{client.Id}", ClientResponse.From(client));
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id, UpdateClientRequest request, HttpContext http, ZelvoDbContext db, ITenantContext tenant, ILicenseService licenses, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(db, tenant, cancellationToken);
        var client = await db.Clients.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        if (http.Request.Headers.IfMatch.Count > 0 && !FormsCommon.Matches(http, client.Version))
        {
            return ApiProblem.Create(StatusCodes.Status412PreconditionFailed, "version-mismatch", "The client was changed meanwhile. Load it again.");
        }

        if (request.Name is not null)
        {
            if (Name(request.Name) is not { } name)
            {
                return NameProblem();
            }

            client.Name = name;
        }

        if (request.EmailDomains is not null)
        {
            var (domains, problem) = await DomainsAsync(db, request.EmailDomains, id, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            client.EmailDomains = domains;
        }

        if (request.Active is { } active && active != client.Active)
        {
            if (active && await LimitProblemAsync(db, licenses, cancellationToken) is { } full)
            {
                return full;
            }

            client.Active = active;
        }

        client.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        FormsCommon.SetETag(http, client.Version);
        return TypedResults.Ok(ClientResponse.From(client));
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var client = await db.Clients.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        db.Clients.Remove(client);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation })
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-in-use", "The client has people, records or settings. Make it inactive instead.");
        }

        return TypedResults.NoContent();
    }

    internal static async Task<IResult> SetAccessAsync(Guid id, SetClientAccessRequest request, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        var users = (request.UserIds ?? []).ToHashSet();
        var groups = (request.GroupIds ?? []).ToHashSet();
        if (await db.Users.CountAsync(u => users.Contains(u.Id) && u.ClientId == null && u.Status == Data.Identity.UserStatus.Active, cancellationToken) != users.Count)
        {
            return UserEndpoints.Validation("userIds", "Choose active people of the organisation itself, not of a client.");
        }

        if (await db.SupportGroups.CountAsync(g => groups.Contains(g.Id), cancellationToken) != groups.Count)
        {
            return UserEndpoints.Validation("groupIds", "Choose groups of this organisation.");
        }

        var current = await db.ClientAccess.Where(a => a.ClientId == id).ToListAsync(cancellationToken);
        db.ClientAccess.RemoveRange(current.Where(a => a.UserId is { } u ? !users.Contains(u) : !groups.Contains(a.GroupId!.Value)));
        db.ClientAccess.AddRange(users.Where(u => current.All(a => a.UserId != u)).Select(u => new ClientAccess { ClientId = id, UserId = u }));
        db.ClientAccess.AddRange(groups.Where(g => current.All(a => a.GroupId != g)).Select(g => new ClientAccess { ClientId = id, GroupId = g }));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await DetailAsync(db, client, cancellationToken));
    }

    internal static async Task<IResult> AddAdministratorAsync(
        Guid id, AddClientAdministratorRequest request, ZelvoDbContext db, ITenantContext tenant, IKeycloakAdmin keycloak, IOptions<IdentityOptions> identity,
        IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        if (!client.Active)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-inactive", "The client is inactive.");
        }

        if (FirstAdministrator.NormalizeEmail(request.Email) is not { } email)
        {
            return UserEndpoints.Validation("email", "Use a valid email address.");
        }

        var name = request.DisplayName?.Trim() is { Length: > 0 } given ? given : email.Split('@')[0];
        string subject;
        try
        {
            var space = name.IndexOf(' ', StringComparison.Ordinal);
            subject = await keycloak.FindOrCreateUserAsync(identity.Value.RealmFor(tenant.Slug!), email, space > 0 ? name[..space] : name, space > 0 ? name[(space + 1)..] : string.Empty, cancellationToken);
        }
        catch (Exception ex) when (ex is KeycloakAdminException or HttpRequestException)
        {
            return ApiProblem.Create(StatusCodes.Status502BadGateway, "identity-provider-unavailable", "The sign-in service did not accept the person. Nothing was changed.");
        }

        var person = await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(u => u.Subject == subject || u.Email == email, cancellationToken);
        if (person is not null && (person.ClientId != id || person.ErasedAt is not null || person.Status != Data.Identity.UserStatus.Active))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "person-not-of-client", "Someone with this email address exists who is not an active person of this client.");
        }

        if (person is null)
        {
            person = new Data.Identity.UserAccount { Subject = subject, Email = email, DisplayName = name, Status = Data.Identity.UserStatus.Active, ClientId = id };
            db.Users.Add(person);
        }

        var role = await db.Roles.SingleAsync(r => r.Key == Data.Identity.BuiltInRoles.ClientAdmin, cancellationToken);
        if (person.Roles.All(r => r.RoleId != role.Id))
        {
            person.Roles.Add(new Data.Identity.UserRole { UserId = person.Id, RoleId = role.Id, Role = role });
        }

        var now = time.GetUtcNow();
        foreach (var earlier in await db.AccountSetupLinks.Where(l => l.UserId == person.Id && l.UsedAt == null && l.ExpiresAt > now).ToListAsync(cancellationToken))
        {
            earlier.ExpiresAt = now;
        }

        var token = FirstAdministrator.NewToken();
        var link = new Data.Identity.AccountSetupLink { UserId = person.Id, TokenHash = FirstAdministrator.Hash(token), CreatedAt = now, ExpiresAt = now + Data.Identity.AccountSetupLink.Lifetime };
        db.AccountSetupLinks.Add(link);
        audit.Add(AuditCategory.Security, "client.administrator-added", "client", id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["userId"] = person.Id.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        var host = await db.TenantDomains.Where(d => d.ClientId == id && d.Status == Data.Branding.DomainStatus.Verified).OrderBy(d => d.Host).Select(d => d.Host).FirstOrDefaultAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/users/{person.Id}", new ClientAdministratorResponse(person.Id, email, token, host, link.ExpiresAt));
    }

    internal static async Task<IResult> ExportAsync(Guid id, ZelvoDbContext db, ClientExport export, IAuditLog audit, CancellationToken cancellationToken)
    {
        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        await audit.RecordAsync(AuditCategory.View, "client.exported", "client", id.ToString(), null, cancellationToken);
        var file = new FileStream(Path.Combine(Path.GetTempPath(), $"zelvo-client-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await export.WriteAsync(client, file, cancellationToken);
            file.Position = 0;
            return TypedResults.File(file, "application/zip", $"{client.Key}-{DateTimeOffset.UtcNow:yyyyMMdd}.zip");
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }

    internal static async Task<IResult> EraseAsync(
        Guid id, EraseClientRequest request, ZelvoDbContext db, ITenantContext tenant, ClientEraser eraser, StatusPage.StatusPageCache status, CancellationToken cancellationToken)
    {
        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return NotFound();
        }

        if (request.Key?.Trim() != client.Key)
        {
            return UserEndpoints.Validation("key", "Type the client's key to erase it.");
        }

        if (client.Active)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-active", "Make the client inactive first.");
        }

        try
        {
            var rows = await eraser.EraseAsync(client, cancellationToken);
            status.Forget(tenant.TenantId!.Value);
            return TypedResults.Ok(new ClientErasedResponse(rows.Values.Sum(), rows));
        }
        catch (ClientStillReferencedException exception)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "client-referenced", $"Records of the organisation still refer to this client ({exception.Table}). Nothing was erased.");
        }
        catch (Exception exception) when (exception is KeycloakAdminException or HttpRequestException)
        {
            return ApiProblem.Create(StatusCodes.Status502BadGateway, "identity-provider-unavailable", "The sign-in service did not remove the client's people. Nothing was erased; try again.");
        }
    }

    /// <summary>Task T2: the client a settings call names with <c>?client=</c>; none for the organisation's own settings.</summary>
    internal static async Task<(Guid? Client, IResult? Problem)> NamedAsync(string? client, ZelvoDbContext db, CancellationToken cancellationToken) =>
        string.IsNullOrEmpty(client) || client == ClientFocus.OwnValue ? (null, null)
        : Guid.TryParse(client, out var id) && await db.Clients.AnyAsync(c => c.Id == id, cancellationToken) ? (id, null)
        : (null, NotFound());

    internal static IResult NotFound() => ApiProblem.Create(StatusCodes.Status404NotFound, "client-not-found", "There is no such client.");

    private static async Task<ClientDetailResponse> DetailAsync(ZelvoDbContext db, ClientOrganisation client, CancellationToken cancellationToken)
    {
        var access = await db.ClientAccess.AsNoTracking().Where(a => a.ClientId == client.Id).ToListAsync(cancellationToken);
        var userIds = access.Select(a => a.UserId).OfType<Guid>().ToList();
        var groupIds = access.Select(a => a.GroupId).OfType<Guid>().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).OrderBy(u => u.DisplayName ?? u.Email)
            .Select(u => new PersonRef(u.Id, u.DisplayName ?? u.Email)).ToListAsync(cancellationToken);
        var groups = await db.SupportGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToListAsync(cancellationToken);
        return new ClientDetailResponse(ClientResponse.From(client),
            await db.Users.CountAsync(u => u.ClientId == client.Id && u.ErasedAt == null, cancellationToken),
            await db.Tickets.CountAsync(t => t.ClientId == client.Id && t.State != Data.Tickets.TicketState.Resolved && t.State != Data.Tickets.TicketState.Closed, cancellationToken),
            users, [.. groups.Select(g => ServiceDesk.NamedRef.From(g.Id, g.Name)).OrderBy(g => g.Name.En, StringComparer.OrdinalIgnoreCase)]);
    }

    // Counting against the license and unique email domains need one change at a time.
    private static async Task LockAsync(ZelvoDbContext db, ITenantContext tenant, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('zelvo.clients'), hashtext({tenant.TenantId!.Value.ToString()}))", cancellationToken);

    private static async Task<IResult?> LimitProblemAsync(ZelvoDbContext db, ILicenseService licenses, CancellationToken cancellationToken)
    {
        var most = licenses.Current.MaxClients;
        return await db.Clients.CountAsync(c => c.Active, cancellationToken) < most ? null
            : ApiProblem.Create(StatusCodes.Status409Conflict, "client-limit", $"The license allows {most} active clients.");
    }

    private static LocalizedText? Name(LocalizedTextInput dto)
    {
        var name = ServiceDesk.DirectoryProblems.Clean(dto);
        return name.HasAnyValue && ServiceDesk.DirectoryProblems.Fits(name, ClientOrganisation.NameMaxLength) ? name : null;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem NameProblem() =>
        UserEndpoints.Validation("name", $"Give a name in English or Arabic, up to {ClientOrganisation.NameMaxLength} characters.");

    private static async Task<(List<string> Domains, IResult? Problem)> DomainsAsync(
        ZelvoDbContext db, IReadOnlyList<string> given, Guid? except, CancellationToken cancellationToken)
    {
#pragma warning disable CA1308 // Domains are kept in lower case.
        var domains = given.Select(d => d.Trim().TrimStart('@').ToLowerInvariant()).Where(d => d.Length > 0).Distinct(StringComparer.Ordinal).ToList();
#pragma warning restore CA1308
        if (domains.Count > ClientOrganisation.EmailDomainsMax || domains.Any(d => d.Length > 253 || !d.Contains('.', StringComparison.Ordinal) || Uri.CheckHostName(d) != UriHostNameType.Dns))
        {
            return ([], UserEndpoints.Validation("emailDomains", $"Enter up to {ClientOrganisation.EmailDomainsMax} email domains such as example.com."));
        }

        return domains.Count > 0 && await db.Clients.AnyAsync(c => c.Id != except && c.EmailDomains.Any(d => domains.Contains(d)), cancellationToken)
            ? ([], ApiProblem.Create(StatusCodes.Status409Conflict, "email-domain-taken", "Another client has one of these email domains."))
            : (domains, null);
    }
}

/// <summary>Client mode.</summary>
/// <param name="Enabled">Whether clients can be added.</param>
/// <param name="Clients">How many clients there are.</param>
/// <param name="ActiveClients">How many are active.</param>
/// <param name="MaxClients">How many active clients the license allows.</param>
internal sealed record ClientModeResponse(bool Enabled, int Clients, int ActiveClients, int MaxClients);

/// <summary>Turns client mode on or off.</summary>
public sealed class SetClientModeRequest
{
    /// <summary>On or off.</summary>
    [Required]
    public bool? Enabled { get; init; }
}

/// <summary>A client.</summary>
/// <param name="Id">Client id.</param>
/// <param name="Key">Short key.</param>
/// <param name="Name">Name in English and Arabic.</param>
/// <param name="Active">Whether it is served.</param>
/// <param name="EmailDomains">People with an address of these domains belong to it.</param>
/// <param name="CreatedAt">When it was added.</param>
internal sealed record ClientResponse(Guid Id, string Key, LocalizedTextDto Name, bool Active, IReadOnlyList<string> EmailDomains, DateTimeOffset CreatedAt)
{
    public static ClientResponse From(ClientOrganisation client) =>
        new(client.Id, client.Key, LocalizedTextDto.From(client.Name), client.Active, client.EmailDomains, client.CreatedAt);
}

/// <summary>A client with who serves it.</summary>
/// <param name="Client">The client.</param>
/// <param name="People">How many people belong to it.</param>
/// <param name="OpenTickets">How many of its tickets are open.</param>
/// <param name="Users">Staff who serve it by name.</param>
/// <param name="Groups">Groups whose members serve it, and which get its tickets.</param>
internal sealed record ClientDetailResponse(ClientResponse Client, int People, int OpenTickets, IReadOnlyList<Zelvo.Api.Identity.PersonRef> Users, IReadOnlyList<ServiceDesk.NamedRef> Groups);

/// <summary>A new client.</summary>
public sealed class CreateClientRequest
{
    /// <summary>Short key: lower-case letters, digits and hyphens. Never changes.</summary>
    [Required]
    [StringLength(ClientOrganisation.KeyMaxLength, MinimumLength = 1)]
    public string? Key { get; init; }

    /// <summary>Name in English and Arabic (at least one).</summary>
    [Required]
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Email domains whose people belong to the client.</summary>
    [MaxLength(ClientOrganisation.EmailDomainsMax)]
    public IReadOnlyList<string>? EmailDomains { get; init; }
}

/// <summary>Changes to a client; only what is sent.</summary>
public sealed class UpdateClientRequest
{
    /// <summary>Name in English and Arabic (at least one).</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>The complete list of email domains.</summary>
    [MaxLength(ClientOrganisation.EmailDomainsMax)]
    public IReadOnlyList<string>? EmailDomains { get; init; }

    /// <summary>Whether it is served.</summary>
    public bool? Active { get; init; }
}

/// <summary>A client's new administrator.</summary>
public sealed class AddClientAdministratorRequest
{
    /// <summary>Email address; the person signs in with it.</summary>
    [Required]
    [StringLength(Data.Identity.UserAccount.EmailMaxLength)]
    public string? Email { get; init; }

    /// <summary>Display name.</summary>
    [StringLength(Data.Identity.UserAccount.DisplayNameMaxLength)]
    public string? DisplayName { get; init; }
}

/// <summary>A client's administrator with the one-time setup token.</summary>
/// <param name="UserId">The person.</param>
/// <param name="Email">Their email address.</param>
/// <param name="Token">Shown once: the link is <c>/en/account-setup#token</c> on the client's portal.</param>
/// <param name="Host">The client's verified host; null when it uses the organisation's.</param>
/// <param name="ExpiresAt">When the link stops working.</param>
internal sealed record ClientAdministratorResponse(Guid UserId, string Email, string Token, string? Host, DateTimeOffset ExpiresAt);

/// <summary>Confirms erasing a client.</summary>
public sealed class EraseClientRequest
{
    /// <summary>The client's key, typed again.</summary>
    [Required]
    public string? Key { get; init; }
}

/// <summary>What was erased.</summary>
/// <param name="Rows">Rows in total.</param>
/// <param name="Tables">Rows per table.</param>
internal sealed record ClientErasedResponse(int Rows, IReadOnlyDictionary<string, int> Tables);

/// <summary>Who serves a client: the complete lists.</summary>
public sealed class SetClientAccessRequest
{
    /// <summary>People.</summary>
    [MaxLength(1000)]
    public IReadOnlyList<Guid>? UserIds { get; init; }

    /// <summary>Groups.</summary>
    [MaxLength(500)]
    public IReadOnlyList<Guid>? GroupIds { get; init; }
}
