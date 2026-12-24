using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Zelvo.Data.Tenancy;

/// <summary>
/// Sets the PostgreSQL settings <c>zelvo.tenant_id</c>, <c>zelvo.client_scope</c> and
/// <c>zelvo.client_focus</c> every time EF Core opens a connection. Row-level security policies
/// compare each row's <c>tenant_id</c> and <c>client_id</c> with them, so the application role only
/// ever sees and writes rows of the current tenant and of the caller's clients (module 30). When no
/// tenant is set the setting is cleared and tenant-owned tables return no rows (fail closed); an
/// unset client scope shows no client's rows.
/// </summary>
public sealed class TenantConnectionInterceptor(ITenantContext tenantContext) : DbConnectionInterceptor
{
    /// <summary>Name of the PostgreSQL setting read by the tenant policies.</summary>
    public const string SettingName = "zelvo.tenant_id";

    /// <summary>Name of the PostgreSQL setting read by the client policies.</summary>
    public const string ClientScopeSetting = "zelvo.client_scope";

    /// <summary>Name of the PostgreSQL setting that narrows lists to one client.</summary>
    public const string ClientFocusSetting = "zelvo.client_focus";

    private const string Sql = "SELECT set_config('" + SettingName + "', @tenant, false), set_config('" + ClientScopeSetting
        + "', @clients, false), set_config('" + ClientFocusSetting + "', @focus, false)";

    /// <inheritdoc />
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection);
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private NpgsqlCommand CreateCommand(DbConnection connection)
    {
        var command = new NpgsqlCommand(Sql, (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("tenant", tenantContext.TenantId?.ToString() ?? string.Empty);
        command.Parameters.AddWithValue("clients", tenantContext.Clients.Setting);
        command.Parameters.AddWithValue("focus", tenantContext.ClientFocus.Setting);
        return command;
    }
}

/// <summary>Changes the clients of a scope whose connection may already be open.</summary>
public static class ClientScopeExtensions
{
    /// <summary>
    /// Works for <paramref name="scope"/> until the returned value is disposed, then for the clients
    /// before. Use it to widen a request to a lookup that must see other clients (never to answer
    /// with their data), or to narrow a job to the client whose record it works on.
    /// </summary>
    public static async Task<IAsyncDisposable> UseClientsAsync(
        this ITenantContext tenantContext, ZelvoDbContext db, ClientScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(db);
        var before = tenantContext.Clients;
        await ApplyAsync(tenantContext, db, scope, cancellationToken).ConfigureAwait(false);
        return new Restore(tenantContext, db, before);
    }

    private static async Task ApplyAsync(ITenantContext tenantContext, ZelvoDbContext db, ClientScope scope, CancellationToken cancellationToken)
    {
        tenantContext.SetClients(scope);
        var connection = db.Database.GetDbConnection();
        if (connection.State == ConnectionState.Open)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT set_config('" + TenantConnectionInterceptor.ClientScopeSetting + "', @clients, false)";
            command.Transaction = db.Database.CurrentTransaction is { } transaction
                ? Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(transaction) : null;
            command.Parameters.Add(new NpgsqlParameter("clients", scope.Setting));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Restore(ITenantContext tenantContext, ZelvoDbContext db, ClientScope before) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await ApplyAsync(tenantContext, db, before, CancellationToken.None).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InFailedSqlTransaction)
            {
                // The transaction failed: its connection takes no more commands, and the next one
                // opened sets the clients again.
                tenantContext.SetClients(before);
            }
        }
    }
}
