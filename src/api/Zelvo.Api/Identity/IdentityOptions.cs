namespace Zelvo.Api.Identity;

/// <summary>
/// Identity settings (section <c>Identity</c>). Each tenant has its own Keycloak realm named
/// <c>{RealmPrefix}{tenant slug}</c>; tokens are accepted only from the realm of the request's tenant.
/// </summary>
internal sealed class IdentityOptions
{
    public const string Section = "Identity";

    /// <summary>Keycloak's address as browsers see it; token issuers start with it.</summary>
    public string PublicUrl { get; set; } = "http://localhost:8180";

    /// <summary>Keycloak's address from the server (keys, admin API). Defaults to <see cref="PublicUrl"/>.</summary>
    public string? InternalUrl { get; set; }

    /// <summary>Prefix of tenant realm names.</summary>
    public string RealmPrefix { get; set; } = "zelvo-";

    /// <summary>Audience the API requires in access tokens.</summary>
    public string Audience { get; set; } = "zelvo-api";

    /// <summary>Token <c>acr</c> values that mean the user signed in with a second factor.</summary>
    public IList<string> MfaAcrValues { get; init; } = ["mfa"];

    /// <summary>Allowed clock difference when checking token times.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Client id of the Zelvo service account in Keycloak's master realm.</summary>
    public string ProvisionerClientId { get; set; } = "zelvo-provisioner";

    /// <summary>Secret of <see cref="ProvisionerClientId"/>. Empty: the API cannot change Keycloak settings.</summary>
    public string? ProvisionerClientSecret { get; set; }

    /// <summary>
    /// Task M3 (ASVS V7.1.2, decision 23): most sign-in sessions one person may have in a realm at a
    /// time; a new sign-in beyond it ends the oldest. 0 turns the limit off.
    /// </summary>
    public int MaxSessionsPerPerson { get; set; } = 5;

    /// <summary>Task M3 (ASVS V6.2.12): the optional breached-password check (section <c>Identity:BreachedPasswords</c>).</summary>
    public BreachedPasswordOptions BreachedPasswords { get; init; } = new();

    public string BackchannelUrl => (InternalUrl is { Length: > 0 } url ? url : PublicUrl).TrimEnd('/');

    public string RealmFor(string tenantSlug) => RealmPrefix + tenantSlug;

    public string IssuerFor(string tenantSlug) => $"{PublicUrl.TrimEnd('/')}/realms/{RealmFor(tenantSlug)}";
}

/// <summary>
/// Task M3 (ASVS V6.2.12, decision 23): Keycloak checks new passwords against Have I Been Pwned's
/// Pwned Passwords with k-anonymity, asking the API's internal range address, which reaches the
/// range service through the outgoing-request policy. Off by default: it needs internet.
/// </summary>
internal sealed class BreachedPasswordOptions
{
    /// <summary>Whether realms get the <c>zelvoBreachedPassword</c> policy and the range address answers.</summary>
    public bool Enabled { get; set; }

    /// <summary>Shared token Keycloak sends (<c>X-Zelvo-Internal-Token</c>), at least 16 characters.</summary>
    public string? Token { get; set; }

    /// <summary>The range service; the first five characters of the SHA-1 hash are appended.</summary>
    public Uri RangeUrl { get; set; } = new("https://api.pwnedpasswords.com/range/");

    /// <summary>How long one range request may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>Private networks the range service may be on (a mirror on the customer's network).</summary>
    /// <remarks>Read by <see cref="Zelvo.Integrations.OutboundNetworkOptions.Read"/>, not bound (networks are not plain values).</remarks>
    internal Zelvo.Integrations.OutboundNetworkOptions Network { get; } = new();
}
