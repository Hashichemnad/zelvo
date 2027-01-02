using Microsoft.EntityFrameworkCore.Migrations;

namespace Zelvo.Data.Migrations;

/// <summary>
/// Row-level security for tenant-owned tables. Every migration that creates a table with a
/// <c>tenant_id</c> column calls <see cref="EnableTenantIsolation"/> for it; a test checks that
/// no such table is left without it.
/// </summary>
public static class TenantIsolationMigrationExtensions
{
    /// <summary>
    /// Enables and forces row-level security on <paramref name="table"/> and adds the policy that
    /// limits reads and writes to rows whose <c>tenant_id</c> is the connection's current tenant.
    /// </summary>
    public static void EnableTenantIsolation(this MigrationBuilder migrationBuilder, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var name = QuoteIdentifier(table);
        migrationBuilder.Sql($"""
            ALTER TABLE {name} ENABLE ROW LEVEL SECURITY;
            ALTER TABLE {name} FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON {name}
                USING (tenant_id = zelvo_current_tenant_id())
                WITH CHECK (tenant_id = zelvo_current_tenant_id());
            """);
    }

    /// <summary>Removes what <see cref="EnableTenantIsolation"/> added.</summary>
    public static void DisableTenantIsolation(this MigrationBuilder migrationBuilder, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var name = QuoteIdentifier(table);
        migrationBuilder.Sql($"""
            DROP POLICY IF EXISTS tenant_isolation ON {name};
            ALTER TABLE {name} NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE {name} DISABLE ROW LEVEL SECURITY;
            """);
    }

    private static string QuoteIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier) || !identifier.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
        {
            throw new ArgumentException("Table names are lower-case letters, digits and underscores.", nameof(identifier));
        }

        return $"\"{identifier}\"";
    }
}

/// <summary>
/// The second partition of a multi-client tenant (module 30, task T1): policies named
/// <c>client_isolation</c>, restrictive, so they narrow the tenant policy and never widen it. Every
/// migration that creates a tenant-owned table calls one of these for it, or records in
/// <see cref="Clients.ClientPartition.WithoutClient"/> why it needs none; a test checks it.
/// </summary>
public static class ClientIsolationMigrationExtensions
{
    // Scalar sub-selects: PostgreSQL works each function out once per query, not per row.
    private const string All = "(SELECT zelvo_clients_all())";
    private const string Only = "(SELECT zelvo_clients_only())";
    private const string Ids = "(SELECT zelvo_client_ids())::uuid[]";
    private const string RecordsAll = "(SELECT zelvo_records_all())";
    private const string RecordsOwn = "(SELECT zelvo_records_own())";
    private const string RecordsIds = "(SELECT zelvo_records_ids())::uuid[]";

    /// <summary>
    /// Records of a client (tickets, items, chats): the organisation's own rows are hidden from
    /// callers limited to clients, and lists can be narrowed to one client.
    /// </summary>
    /// <param name="migrationBuilder">The migration.</param>
    /// <param name="table">Table with a client column.</param>
    /// <param name="fillFrom">Columns and tables a new row takes its client from when none is given, in order; then the session's client.</param>
    /// <param name="column">The client column.</param>
    public static void EnableClientRecords(this MigrationBuilder migrationBuilder, string table, (string Column, string Table)[]? fillFrom = null, string column = "client_id")
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"""
            CREATE POLICY client_isolation ON "{table}" AS RESTRICTIVE
                USING ({RecordsAll} OR {column} = ANY({RecordsIds}) OR ({column} IS NULL AND {RecordsOwn}))
                WITH CHECK ({All} OR {column} = ANY({Ids}) OR ({column} IS NULL AND NOT {Only}));
            """);
        FillClient(migrationBuilder, table, column, fillFrom);
    }

    /// <summary>
    /// Settings and people of the organisation or of one client (users, calendars, SLA policies):
    /// everyone reads the organisation's own rows, only callers not limited to clients change them.
    /// </summary>
    public static void EnableClientShared(this MigrationBuilder migrationBuilder, string table, (string Column, string Table)[]? fillFrom = null, string column = "client_id") =>
        Shared(migrationBuilder, table, column, $"{column} IS NULL", fillFrom);

    /// <summary>
    /// Catalogs, services and articles: callers limited to clients read the organisation's own rows
    /// only when it offers them (<c>offered_to</c>: null no, empty every client, else those listed).
    /// </summary>
    public static void EnableClientOffered(this MigrationBuilder migrationBuilder, string table) =>
        Shared(migrationBuilder, table, "client_id",
            $"(client_id IS NULL AND (NOT {Only} OR offered_to = '{{}}'::uuid[] OR offered_to && {Ids}))", null);

    /// <summary>
    /// Details of client-owned rows: visible when every parent they name is. Callers limited to
    /// clients never see rows that name none.
    /// </summary>
    public static void EnableClientThrough(this MigrationBuilder migrationBuilder, string table, params (string Column, string Table, string Key)[] parents)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentNullException.ThrowIfNull(parents);
        var visible = string.Join(" AND ", parents.Select(p =>
            $"({table}.{p.Column} IS NULL OR EXISTS (SELECT 1 FROM {p.Table} parent WHERE parent.{p.Key} = {table}.{p.Column}))"));
        var named = $"(NOT {Only} OR num_nonnulls({string.Join(", ", parents.Select(p => $"{table}.{p.Column}"))}) > 0)";
        migrationBuilder.Sql($"""
            CREATE POLICY client_isolation ON "{table}" AS RESTRICTIVE
                USING ({RecordsAll} OR ({visible} AND {named}))
                WITH CHECK ({All} OR ({visible} AND {named}));
            """);
    }

    private static void Shared(MigrationBuilder migrationBuilder, string table, string column, string sharedRead, (string Column, string Table)[]? fillFrom)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var write = $"{All} OR {column} = ANY({Ids}) OR ({column} IS NULL AND NOT {Only})";
        migrationBuilder.Sql($"""
            CREATE POLICY client_isolation ON "{table}" AS RESTRICTIVE
                USING ({All} OR {column} = ANY({Ids}) OR {sharedRead})
                WITH CHECK ({write});
            CREATE POLICY client_isolation_delete ON "{table}" AS RESTRICTIVE FOR DELETE USING ({write});
            """);
        FillClient(migrationBuilder, table, column, fillFrom);
    }

    private static void FillClient(MigrationBuilder migrationBuilder, string table, string column, (string Column, string Table)[]? fillFrom)
    {
        var arguments = string.Join(", ", new[] { column }.Concat((fillFrom ?? []).SelectMany(f => new[] { f.Column, f.Table })).Select(a => $"'{a}'"));
        migrationBuilder.Sql($"""
            CREATE TRIGGER {table}_fill_client BEFORE INSERT ON "{table}"
                FOR EACH ROW EXECUTE FUNCTION zelvo_fill_client({arguments});
            """);
    }
}
