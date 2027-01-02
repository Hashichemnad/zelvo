using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Identity;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Connectors;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Connectors;

/// <summary>
/// Task T2 (decision 4 of the Phase 4 plan): clients with their own Microsoft Entra ID. Each has an
/// identity provider of its own in the tenant's realm (<c>entra-&lt;client key&gt;</c>), left off the
/// sign-in page; the client's portal sends its visitors there.
/// </summary>
internal static class ClientSignIn
{
    private const string Prefix = KeycloakAdminClient.EntraAlias + "-";

    /// <summary>The client whose directory <paramref name="alias"/> is; null for every other sign-in.</summary>
    public static Task<Guid?> OfProviderAsync(ZelvoDbContext db, string? alias, CancellationToken cancellationToken)
    {
        if (alias is null || !alias.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return Task.FromResult<Guid?>(null);
        }

        var key = alias[Prefix.Length..];
        return db.Clients.Where(c => c.Key == key && c.Active).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>The identity provider of the client whose portal the caller is on; null when it has none.</summary>
    public static async Task<string?> ProviderAsync(ZelvoDbContext db, ITenantContext tenant, CancellationToken cancellationToken)
    {
        if (tenant.Clients.OneClient is not { } client)
        {
            return null;
        }

        var settings = await db.Connectors.AsNoTracking().Where(c => c.ClientId == client && c.Active && c.Kind == ConnectorKind.EntraId).Select(c => c.Settings)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return settings.Any(s => ConnectorSettings.Read(s).Entra?.SignIn == true)
            ? KeycloakAdminClient.AliasOf(KeycloakAdminClient.EntraAlias, await db.Clients.Where(c => c.Id == client).Select(c => c.Key).SingleAsync(cancellationToken).ConfigureAwait(false))
            : null;
    }
}
