using System.Text.RegularExpressions;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Clients;

/// <summary>
/// A client organisation served inside the tenant (module 30, task T1): the second partition below
/// the tenant. Its requesters, tickets, items and settings carry its id, and PostgreSQL shows them
/// only to people and integrations that serve it.
/// </summary>
public sealed partial class ClientOrganisation : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Key"/>.</summary>
    public const int KeyMaxLength = 40;

    /// <summary>Maximum length of each language of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 200;

    /// <summary>Maximum number of <see cref="EmailDomains"/>.</summary>
    public const int EmailDomainsMax = 50;

    /// <summary>Lower-case letters, digits and inner hyphens.</summary>
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,38}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    public static partial Regex KeyPattern();

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Short key, unique in the tenant, for example <c>acme</c>. Never changes.</summary>
    public required string Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public required LocalizedText Name { get; set; }

    /// <summary>
    /// Whether the client is served. The people of an inactive client cannot sign in; its records
    /// stay, for staff. Active clients count against the license.
    /// </summary>
    public bool Active { get; set; } = true;

    /// <summary>Requesters who sign in or write with an address of these domains belong to the client.</summary>
    public List<string> EmailDomains { get; set; } = [];

    /// <summary>When the client was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When the client was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// A member of staff or a support group serves a client (task T1). Staff without any see only the
/// organisation's own records; holders of <see cref="ClientPermissions.All"/> see every client.
/// </summary>
public sealed class ClientAccess : ITenantOwned, IAuditedEntity
{
    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The client served.</summary>
    public required Guid ClientId { get; init; }

    /// <summary>The person; exactly one of person and group is set.</summary>
    public Guid? UserId { get; init; }

    /// <summary>The group whose members serve the client, and which its tickets may be routed to.</summary>
    public Guid? GroupId { get; init; }

    /// <summary>When access was given.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Which clients an integration works for (decision 2 of the Phase 4 plan).</summary>
public enum ClientAccessMode
{
    /// <summary>The organisation's own records only (default).</summary>
    Own,

    /// <summary>Every client.</summary>
    All,

    /// <summary>Only the clients named on it.</summary>
    Listed,
}

/// <summary>Permission keys the data layer needs to know (task T1).</summary>
public static class ClientPermissions
{
    /// <summary>See and work for every client without being assigned to them (tenant administrators).</summary>
    public const string All = "clients.all";
}
