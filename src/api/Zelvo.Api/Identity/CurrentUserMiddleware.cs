using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Zelvo.Api.Conventions;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

using Zelvo.Tickets;

namespace Zelvo.Api.Identity;

/// <summary>
/// For signed-in requests: finds the user's Zelvo record (creating it, as a requester, at the
/// first sign-in), keeps email and name in step with Keycloak, refuses disabled users and works
/// out the permissions that apply. After a UAE PASS sign-in it also applies the GOV-1 rules:
/// staff need a verified account (SOP2+), requesters the tenant's minimum level, and a verified
/// UAE PASS sign-in counts as the second factor for staff when the tenant allows it.
/// </summary>
internal sealed class CurrentUserMiddleware(RequestDelegate next)
{
    private static readonly TimeSpan LastSeenResolution = TimeSpan.FromHours(1);

    public async Task InvokeAsync(
        HttpContext context, ZelvoDbContext db, CurrentUser currentUser, AuditContext auditContext,
        IOptions<IdentityOptions> options, Settings.TenantSettingsStore settings, Integrations.ApiClientDirectory clients, ITenantContext tenant)
    {
        // Task T1: accounts are looked up in every client; then the request is limited to its
        // caller's clients before any endpoint runs.
        var hostClient = tenant.Clients.OneClient;
        if (tenant.TenantId is not null)
        {
            tenant.SetClients(ClientScope.All);
        }

        if (hostClient is { } portal && !await db.Clients.AnyAsync(c => c.Id == portal && c.Active, context.RequestAborted).ConfigureAwait(false))
        {
            // Task T2: the portal of a client that is not served any more.
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "client-inactive", "The service for this organisation has ended.").ConfigureAwait(false);
            return;
        }

        var principal = context.User;
        if (principal.Identity?.IsAuthenticated == true && principal.HasClaim(c => c.Type == Integrations.ApiClientClaims.ClientId))
        {
            // An integration (module 14): its role narrowed by its scopes. Revoked or expired
            // integrations are refused at once, even with a token that has not expired yet.
            var client = await clients.ForPrincipalAsync(principal, context.RequestAborted).ConfigureAwait(false);
            if (client is null || !client.IsUsable(DateTimeOffset.UtcNow))
            {
                context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
                await ApiProblem.WriteAsync(context, StatusCodes.Status401Unauthorized, "credential-revoked",
                    "This API key or OAuth client is revoked, expired or unknown.").ConfigureAwait(false);
                return;
            }

            var role = await db.Roles.AsNoTracking().Include(r => r.Permissions).Include(r => r.FieldRules)
                .AsSplitQuery().SingleAsync(r => r.Id == client.RoleId, context.RequestAborted).ConfigureAwait(false);
            auditContext.SetActor(AuditActorType.ApiClient, client.Id.ToString(), client.Name);
            currentUser.SetClient(client, role);
            if (await tenant.HasClientsAsync(db, context.RequestAborted).ConfigureAwait(false))
            {
                currentUser.LimitToClients();
                tenant.SetClients(await ForClientAsync(principal, client, db, context.RequestAborted).ConfigureAwait(false));
            }

            await next(context).ConfigureAwait(false);
            return;
        }

        if (principal.Identity?.IsAuthenticated == true
            && principal.FindFirstValue(ZelvoClaimTypes.Subject) is { Length: > 0 } subject)
        {
            var account = await LoadOrCreateAsync(db, auditContext, principal, subject, hostClient, context.RequestAborted).ConfigureAwait(false);
            auditContext.SetActor(AuditActorType.User, account.Id.ToString(), account.DisplayName ?? account.Email);
            if (account.Status != UserStatus.Active)
            {
                await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "user-disabled", "This user is disabled.").ConfigureAwait(false);
                return;
            }

            var roles = account.Roles.Select(r => r.Role!).ToList();
            var hasMfa = principal.FindFirstValue(ZelvoClaimTypes.Acr) is { } acr
                && options.Value.MfaAcrValues.Contains(acr, StringComparer.Ordinal);
            if (principal.FindFirstValue(ZelvoClaimTypes.IdentityProvider) == UaePassProvider.Alias)
            {
                var level = UaePassSettings.ParseLevel(principal.FindFirstValue(ZelvoClaimTypes.UaePassLevel));
                var staff = roles.Any(r => r.RequiresMfa);
                var minimum = staff
                    ? UaePassSettings.StaffMinimumLevel
                    : await settings.GetAsync(UaePassSettings.RequesterMinimumLevel, context.RequestAborted).ConfigureAwait(false);
                if (level < minimum)
                {
                    await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "uae-pass-level-too-low",
                        $"This account needs a UAE PASS account of level {minimum} or higher; this sign-in was {level}.").ConfigureAwait(false);
                    return;
                }

                if (!hasMfa && level >= UaePassLevel.SOP2
                    && await settings.GetAsync(UaePassSettings.AcceptAsSecondFactor, context.RequestAborted).ConfigureAwait(false))
                {
                    hasMfa = true;
                }
            }

            currentUser.Set(account, roles, hasMfa);
            if (!await LimitAsync(context, db, tenant, currentUser, account).ConfigureAwait(false))
            {
                return;
            }
        }
        else if (tenant.TenantId is not null && await tenant.HasClientsAsync(db, context.RequestAborted).ConfigureAwait(false))
        {
            // Visitors: the client whose portal they are on, else the organisation's own portal.
            tenant.SetClients(context.GetEndpoint()?.Metadata.GetMetadata<FindsBySecretMetadata>() is not null ? ClientScope.All
                : hostClient is { } visited ? ClientScope.Only(visited) : ClientScope.Own);
        }

        if (!await FocusAsync(context, db, tenant).ConfigureAwait(false))
        {
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    /// <summary>
    /// The clients of an integration. A script runs for the ticket that started it and sees that
    /// ticket's client, a runbook's script that of the run; others (a schedule, a test) work for every client.
    /// </summary>
    private static async Task<ClientScope> ForClientAsync(ClaimsPrincipal principal, Zelvo.Data.Integrations.ApiClient client, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (client.Kind != Zelvo.Data.Integrations.ApiClientKind.Script)
        {
            return ClientAccessRules.ForIntegration(client.ClientAccess, client.ClientIds);
        }

        var ticket = Guid.TryParse(principal.FindFirst(Integrations.ApiClientClaims.ScriptRun)?.Value, out var run)
            ? await db.ScriptRuns.AsNoTracking().Where(r => r.Id == run).Join(db.Tickets, r => r.TicketId, t => (Guid?)t.Id, (r, t) => new { t.ClientId }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null;
        // Task R1: a step of a runbook works for the client of what the runbook runs on, else for the organisation itself.
        if (ticket is null && run != Guid.Empty && await db.RunbookRunSteps.AsNoTracking().Where(s => s.ScriptRunId == run).Join(db.RunbookRuns, s => s.RunId, r => r.Id, (s, r) => new
        {
            Client = db.AlertGroups.Where(g => g.Id == r.AlertGroupId).Select(g => g.ClientId).FirstOrDefault()
                ?? db.ConfigurationItems.Where(i => i.Id == r.ConfigurationItemId).Select(i => i.ClientId).FirstOrDefault(),
        }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } step)
        {
            return step.Client is { } served ? ClientScope.Only(served) : ClientScope.Own;
        }

        return ticket is null ? ClientScope.All : ticket.ClientId is { } of ? ClientScope.Only(of) : ClientScope.Own;
    }

    /// <summary>Limits the request to the person's clients; false when the answer is written (their client is not served any more).</summary>
    private static async Task<bool> LimitAsync(HttpContext context, ZelvoDbContext db, ITenantContext tenant, CurrentUser user, UserAccount account)
    {
        if (!await tenant.HasClientsAsync(db, context.RequestAborted).ConfigureAwait(false))
        {
            return true;
        }

        user.LimitToClients();
        if (account.ClientId is { } client)
        {
            if (!await db.Clients.AnyAsync(c => c.Id == client && c.Active, context.RequestAborted).ConfigureAwait(false))
            {
                await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "client-inactive", "The service for your organisation has ended.").ConfigureAwait(false);
                return false;
            }

            tenant.SetClients(ClientScope.Only(client));
        }
        else if (!user.Has(ClientPermissions.All))
        {
            tenant.SetClients(await ClientAccessRules.ForStaffAsync(db, account.Id, context.RequestAborted).ConfigureAwait(false));
        }

        return true;
    }

    /// <summary>
    /// <c>?client=</c> on any read narrows its records to one client, or to the organisation's own
    /// (<c>own</c>), within what the caller may see; the database applies it. On a request that
    /// makes a record it names the client the record is for.
    /// </summary>
    private static async Task<bool> FocusAsync(HttpContext context, ZelvoDbContext db, ITenantContext tenant)
    {
        var read = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
        if (tenant.TenantId is null || (!read && !HttpMethods.IsPost(context.Request.Method)) || context.Request.Query["client"].ToString() is not { Length: > 0 } value)
        {
            return true;
        }

        if (!ClientFocus.TryParse(value, out var focus))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status400BadRequest, "client-invalid", "client is a client's id, or own.").ConfigureAwait(false);
            return false;
        }

        if (read)
        {
            tenant.SetClientFocus(focus);
            return true;
        }

        if (focus.ClientId is { } client && !await db.Clients.AnyAsync(c => c.Id == client && c.Active, context.RequestAborted).ConfigureAwait(false))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status404NotFound, "client-not-found", "There is no such active client.").ConfigureAwait(false);
            return false;
        }

        tenant.NewRecordsClient = focus.ClientId;
        return true;
    }

    private static async Task<UserAccount> LoadOrCreateAsync(
        ZelvoDbContext db, AuditContext auditContext, ClaimsPrincipal principal, string subject, Guid? hostClient, CancellationToken cancellationToken)
    {
        var email = Truncate(principal.FindFirstValue("email"), UserAccount.EmailMaxLength);
        var name = Truncate(principal.FindFirstValue("name") ?? principal.FindFirstValue("preferred_username"), UserAccount.DisplayNameMaxLength);
        var now = DateTimeOffset.UtcNow;

        var account = await Query(db).SingleOrDefaultAsync(u => u.Subject == subject, cancellationToken).ConfigureAwait(false);
        if (account is null && email is not null && string.Equals(principal.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase)
            && await ClaimContactAsync(db, auditContext, email, subject, cancellationToken).ConfigureAwait(false) is { } claimed)
        {
            return claimed;
        }

        if (account is null)
        {
            var requester = await db.Roles.SingleAsync(r => r.Key == BuiltInRoles.Requester, cancellationToken).ConfigureAwait(false);
            account = new UserAccount { Subject = subject, Email = email, DisplayName = name, LastSeenAt = now,
                // Tasks T1, T2: a new person belongs to the client whose directory they signed in with, else
                // whose email domain they have, else whose portal they came to.
                ClientId = await Connectors.ClientSignIn.OfProviderAsync(db, principal.FindFirstValue(ZelvoClaimTypes.IdentityProvider), cancellationToken).ConfigureAwait(false)
                    ?? await ClientAccessRules.ForEmailAsync(db, email, cancellationToken).ConfigureAwait(false) ?? hostClient };
            account.Roles.Add(new UserRole { UserId = account.Id, RoleId = requester.Id });
            db.Users.Add(account);

            // The new user is the actor of its own creation.
            auditContext.SetActor(AuditActorType.User, account.Id.ToString(), name ?? email);
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another request created it first.
                db.ChangeTracker.Clear();
            }

            account = await Query(db).SingleAsync(u => u.Subject == subject, cancellationToken).ConfigureAwait(false);
            return account;
        }

        auditContext.SetActor(AuditActorType.User, account.Id.ToString(), account.DisplayName ?? account.Email);
        var changed = false;
        if (email is not null && email != account.Email)
        {
            account.Email = email;
            changed = true;
        }

        if (name is not null && name != account.DisplayName && account.DisplayName is null)
        {
            account.DisplayName = name;
            changed = true;
        }

        if (account.LastSeenAt is null || now - account.LastSeenAt > LastSeenResolution)
        {
            account.LastSeenAt = now;
            changed = true;
        }

        if (changed)
        {
            account.UpdatedAt = now;
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A parallel request updated it; the values are the same.
                db.ChangeTracker.Clear();
                account = await Query(db).SingleAsync(u => u.Subject == subject, cancellationToken).ConfigureAwait(false);
            }
        }

        return account;
    }

    /// <summary>
    /// Task E2: people who wrote by email or chat before they ever signed in have an account made
    /// for their address. Their first sign-in with that address verified takes it over, with their
    /// tickets.
    /// </summary>
    private static async Task<UserAccount?> ClaimContactAsync(
        ZelvoDbContext db, AuditContext auditContext, string email, string subject, CancellationToken cancellationToken)
    {
        var contact = await ContactAccounts.FindByEmailAsync(db, email, cancellationToken).ConfigureAwait(false);
        if (contact is null || !ContactAccounts.IsContact(contact))
        {
            return null;
        }

        contact.Subject = subject;
        contact.LastSeenAt = DateTimeOffset.UtcNow;
        contact.UpdatedAt = DateTimeOffset.UtcNow;
        auditContext.SetActor(AuditActorType.User, contact.Id.ToString(), contact.DisplayName ?? contact.Email);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Another request claimed it or made the account first.
            db.ChangeTracker.Clear();
        }

        return await Query(db).SingleOrDefaultAsync(u => u.Subject == subject, cancellationToken).ConfigureAwait(false);
    }

    private static IQueryable<UserAccount> Query(ZelvoDbContext db) => db.Users
        .Include(u => u.Roles).ThenInclude(r => r.Role!).ThenInclude(r => r.Permissions)
        .Include(u => u.Roles).ThenInclude(r => r.Role!).ThenInclude(r => r.FieldRules)
        .AsSplitQuery();

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}
