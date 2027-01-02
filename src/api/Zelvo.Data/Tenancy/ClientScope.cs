using System.Globalization;

namespace Zelvo.Data.Tenancy;

/// <summary>
/// A row that can belong to one client of a multi-client tenant (module 30). Its table has a
/// <c>client_id</c> column and a <c>client_isolation</c> policy next to the tenant's; no client
/// means the organisation's own (or, for catalogs, knowledge and settings, shared) row.
/// </summary>
public interface IClientOwned
{
    /// <summary>The client the row belongs to; <see langword="null"/> for the organisation's own rows.</summary>
    Guid? ClientId { get; set; }
}

/// <summary>Which clients' rows a connection may see (PostgreSQL setting <c>zelvo.client_scope</c>).</summary>
public enum ClientScopeKind
{
    /// <summary>The organisation's own rows only. Also what an unset connection gets (fail closed).</summary>
    Own,

    /// <summary>The organisation's own rows and those of the listed clients: staff serving some clients.</summary>
    Listed,

    /// <summary>Only the listed clients' rows, never the organisation's own records: clients' people and integrations limited to clients.</summary>
    Only,

    /// <summary>Every client: administrators, background jobs, and tenants without clients.</summary>
    All,
}

/// <summary>The clients a request or job works for (task T1).</summary>
public sealed record ClientScope
{
    private ClientScope(ClientScopeKind kind, IReadOnlyList<Guid> clients)
    {
        Kind = kind;
        Clients = clients;
    }

    /// <summary>Every client.</summary>
    public static ClientScope All { get; } = new(ClientScopeKind.All, []);

    /// <summary>The organisation's own rows only.</summary>
    public static ClientScope Own { get; } = new(ClientScopeKind.Own, []);

    /// <summary>Which rows.</summary>
    public ClientScopeKind Kind { get; }

    /// <summary>The clients of <see cref="ClientScopeKind.Listed"/> and <see cref="ClientScopeKind.Only"/>.</summary>
    public IReadOnlyList<Guid> Clients { get; }

    /// <summary>The organisation's own rows and those of <paramref name="clients"/>.</summary>
    public static ClientScope Listed(IEnumerable<Guid> clients)
    {
        Guid[] ids = [.. clients.Distinct().Order()];
        return ids.Length == 0 ? Own : new ClientScope(ClientScopeKind.Listed, ids);
    }

    /// <summary>Only the rows of <paramref name="clients"/>; none at all when the list is empty.</summary>
    public static ClientScope Only(params IEnumerable<Guid> clients) => new(ClientScopeKind.Only, [.. clients.Distinct().Order()]);

    /// <summary>Whether a record of <paramref name="clientId"/> (null: the organisation's own) is within the scope.</summary>
    public bool Includes(Guid? clientId) => Kind switch
    {
        ClientScopeKind.All => true,
        ClientScopeKind.Own => clientId is null,
        ClientScopeKind.Listed => clientId is null || Clients.Contains(clientId.Value),
        _ => clientId is { } id && Clients.Contains(id),
    };

    /// <summary>The one client of a scope limited to a single client; otherwise null.</summary>
    public Guid? OneClient => Kind == ClientScopeKind.Only && Clients.Count == 1 ? Clients[0] : null;

    /// <summary>Value of the PostgreSQL setting.</summary>
    public string Setting => Kind switch
    {
        ClientScopeKind.All => "all",
        ClientScopeKind.Own => string.Empty,
        ClientScopeKind.Listed => Ids(),
        _ => "only:" + Ids(),
    };

    private string Ids() => string.Join(',', Clients.Select(c => c.ToString("D", CultureInfo.InvariantCulture)));

    /// <inheritdoc />
    public bool Equals(ClientScope? other) => other is not null && Setting == other.Setting;

    /// <inheritdoc />
    public override int GetHashCode() => Setting.GetHashCode(StringComparison.Ordinal);
}

/// <summary>Narrows a list to one client, or to the organisation's own records, within the scope (<c>?client=</c>).</summary>
public readonly record struct ClientFocus
{
    /// <summary>What the address says for the organisation's own records.</summary>
    public const string OwnValue = "own";

    private ClientFocus(string setting) => Setting = setting;

    /// <summary>No narrowing.</summary>
    public static ClientFocus None { get; } = new(string.Empty);

    /// <summary>The organisation's own records.</summary>
    public static ClientFocus Own { get; } = new(OwnValue);

    /// <summary>Value of the PostgreSQL setting <c>zelvo.client_focus</c>.</summary>
    public string Setting => field ?? string.Empty;

    /// <summary>One client's records.</summary>
    public static ClientFocus Of(Guid clientId) => new(clientId.ToString("D", CultureInfo.InvariantCulture));

    /// <summary>The client; null for none and for the organisation's own.</summary>
    public Guid? ClientId => Guid.TryParse(Setting, out var id) ? id : null;

    /// <summary>Reads <c>?client=</c>: a client id, <c>own</c>, or empty for all; false for anything else.</summary>
    public static bool TryParse(string? value, out ClientFocus focus)
    {
        focus = None;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (value == OwnValue)
        {
            focus = Own;
            return true;
        }

        if (!Guid.TryParseExact(value, "D", out var id))
        {
            return false;
        }

        focus = Of(id);
        return true;
    }
}
