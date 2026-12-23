namespace Zelvo.Data.Tenancy;

/// <summary>The tenant, and the clients of it (module 30), that the current request or job works for.</summary>
public interface ITenantContext
{
    /// <summary>Current tenant id, or <see langword="null"/> when no tenant is set.</summary>
    Guid? TenantId { get; }

    /// <summary>Current tenant slug, or <see langword="null"/> when no tenant is set.</summary>
    string? Slug { get; }

    /// <summary>
    /// The clients whose rows the database shows. Background jobs see every client; each request is
    /// limited to its caller's clients before any endpoint runs.
    /// </summary>
    ClientScope Clients { get; }

    /// <summary>A list narrowed to one client within <see cref="Clients"/>.</summary>
    ClientFocus ClientFocus { get; }

    /// <summary>
    /// The client new records of this request belong to when nothing else decides it (a change, an
    /// item, a calendar): <c>?client=</c> on the request that makes them. Null: the organisation's own.
    /// </summary>
    Guid? NewRecordsClient { get; set; }

    /// <summary>Whether the tenant has clients; null until asked (<see cref="Data.Clients.ClientAccessRules.HasClientsAsync"/>).</summary>
    bool? HasClients { get; set; }

    /// <summary>Sets the tenant. It can be set once per scope; changing it throws.</summary>
    void SetTenant(Guid tenantId, string slug);

    /// <summary>
    /// Sets the clients. Connections opened from now on use them; inside an open transaction use
    /// <see cref="ClientScopeExtensions.UseClientsAsync"/>, which changes the connection too.
    /// </summary>
    void SetClients(ClientScope scope);

    /// <summary>Narrows lists to one client within the scope.</summary>
    void SetClientFocus(ClientFocus focus);
}

/// <summary>Scoped <see cref="ITenantContext"/>: one per request or job.</summary>
public sealed class TenantContext : ITenantContext
{
    /// <inheritdoc />
    public Guid? TenantId { get; private set; }

    /// <inheritdoc />
    public string? Slug { get; private set; }

    /// <inheritdoc />
    public ClientScope Clients { get; private set; } = ClientScope.All;

    /// <inheritdoc />
    public ClientFocus ClientFocus { get; private set; } = ClientFocus.None;

    /// <inheritdoc />
    public Guid? NewRecordsClient { get; set; }

    /// <inheritdoc />
    public bool? HasClients { get; set; }

    /// <inheritdoc />
    public void SetTenant(Guid tenantId, string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant id must not be empty.", nameof(tenantId));
        }

        if (TenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException("The tenant of this scope is already set and cannot change.");
        }

        TenantId = tenantId;
        Slug = slug;
    }

    /// <inheritdoc />
    public void SetClients(ClientScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Clients = scope;
    }

    /// <inheritdoc />
    public void SetClientFocus(ClientFocus focus) => ClientFocus = focus;
}
