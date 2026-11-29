using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class Scripts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_api_clients_credentials",
                table: "api_clients");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_clients_kind",
                table: "api_clients");

            migrationBuilder.CreateTable(
                name: "script_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    script_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dry_run = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    input = table.Column<string>(type: "jsonb", nullable: false),
                    output = table.Column<string>(type: "jsonb", nullable: true),
                    log = table.Column<string>(type: "jsonb", nullable: false),
                    duration_ms = table.Column<long>(type: "bigint", nullable: true),
                    memory_bytes = table.Column<long>(type: "bigint", nullable: true),
                    host_calls = table.Column<int>(type: "integer", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "jsonb", nullable: true),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    token_prefix = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    token_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_script_runs", x => x.id);
                    table.CheckConstraint("ck_script_runs_input", "jsonb_typeof(input) = 'object'");
                    table.CheckConstraint("ck_script_runs_log", "jsonb_typeof(log) = 'array'");
                    table.CheckConstraint("ck_script_runs_status", "status IN ('Queued', 'Running', 'Succeeded', 'Failed')");
                    table.CheckConstraint("ck_script_runs_token_prefix", "token_prefix ~ '^[a-z0-9]{12}$'");
                    table.CheckConstraint("ck_script_runs_trigger", "trigger IN ('Test', 'Manual', 'Workflow', 'Schedule', 'Action')");
                    table.ForeignKey(
                        name: "fk_script_runs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_script_runs_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "script_secrets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    script_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_script_secrets", x => x.id);
                    table.CheckConstraint("ck_script_secrets_name", "name ~ '^[A-Za-z][A-Za-z0-9_]{0,63}$'");
                    table.ForeignKey(
                        name: "fk_script_secrets_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "script_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    script_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    inputs = table.Column<string>(type: "jsonb", nullable: false),
                    outputs = table.Column<string>(type: "jsonb", nullable: false),
                    hosts = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scopes = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_script_versions", x => x.id);
                    table.CheckConstraint("ck_script_versions_approved", "(state IN ('Approved', 'Superseded')) = (approved_at IS NOT NULL)");
                    table.CheckConstraint("ck_script_versions_code", "length(code) <= 204800");
                    table.CheckConstraint("ck_script_versions_inputs", "jsonb_typeof(inputs) = 'array'");
                    table.CheckConstraint("ck_script_versions_outputs", "jsonb_typeof(outputs) = 'array'");
                    table.CheckConstraint("ck_script_versions_source", "source IN ('Manual', 'AppPackage')");
                    table.CheckConstraint("ck_script_versions_state", "state IN ('Draft', 'Approved', 'Superseded', 'Discarded')");
                    table.CheckConstraint("ck_script_versions_timeout", "timeout_seconds BETWEEN 1 AND 30");
                    table.ForeignKey(
                        name: "fk_script_versions_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_script_versions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "scripts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    api_client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    system_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    app_id = table.Column<Guid>(type: "uuid", nullable: true),
                    schedule_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    schedule_every = table.Column<int>(type: "integer", nullable: true),
                    schedule_time = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    schedule_day = table.Column<int>(type: "integer", nullable: true),
                    schedule_input = table.Column<string>(type: "jsonb", nullable: false),
                    next_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    description_en = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    name_en = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scripts", x => x.id);
                    table.CheckConstraint("ck_scripts_key", "key ~ '^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$'");
                    table.CheckConstraint("ck_scripts_schedule_day", "schedule_day IS NULL OR schedule_day BETWEEN 1 AND 28");
                    table.CheckConstraint("ck_scripts_schedule_every", "schedule_every IS NULL OR schedule_every BETWEEN 5 AND 1440");
                    table.CheckConstraint("ck_scripts_schedule_input", "jsonb_typeof(schedule_input) = 'object'");
                    table.CheckConstraint("ck_scripts_schedule_kind", "schedule_kind IN ('None', 'Minutes', 'Daily', 'Weekly', 'Monthly')");
                    table.CheckConstraint("ck_scripts_schedule_time", "schedule_time IS NULL OR schedule_time ~ '^([01][0-9]|2[0-3]):[0-5][0-9]$'");
                    table.ForeignKey(
                        name: "fk_scripts_api_clients_api_client_id",
                        column: x => x.api_client_id,
                        principalTable: "api_clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_scripts_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_scripts_script_versions_current_version_id",
                        column: x => x.current_version_id,
                        principalTable: "script_versions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_scripts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_scripts_users_system_user_id",
                        column: x => x.system_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_clients_credentials",
                table: "api_clients",
                sql: "(kind = 'ApiKey' AND key_prefix IS NOT NULL AND key_hash IS NOT NULL AND keycloak_client_id IS NULL) OR (kind = 'OAuthClient' AND key_prefix IS NULL AND key_hash IS NULL AND keycloak_client_id IS NOT NULL) OR (kind = 'Script' AND key_prefix IS NULL AND key_hash IS NULL AND keycloak_client_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_clients_kind",
                table: "api_clients",
                sql: "kind IN ('ApiKey', 'OAuthClient', 'Script')");

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_script_id",
                table: "script_runs",
                column: "script_id");

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_tenant_id_script_id_created_at",
                table: "script_runs",
                columns: new[] { "tenant_id", "script_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_tenant_id_started_at",
                table: "script_runs",
                columns: new[] { "tenant_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_tenant_id_status_next_attempt_at",
                table: "script_runs",
                columns: new[] { "tenant_id", "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_tenant_id_token_prefix",
                table: "script_runs",
                columns: new[] { "tenant_id", "token_prefix" },
                unique: true,
                filter: "token_prefix IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_ticket_id",
                table: "script_runs",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_script_runs_version_id",
                table: "script_runs",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ix_script_secrets_script_id_name",
                table: "script_secrets",
                columns: new[] { "script_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_script_secrets_tenant_id",
                table: "script_secrets",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_script_versions_one_approved",
                table: "script_versions",
                column: "script_id",
                unique: true,
                filter: "state = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "ix_script_versions_role_id",
                table: "script_versions",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_script_versions_script_id_number",
                table: "script_versions",
                columns: new[] { "script_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_script_versions_tenant_id",
                table: "script_versions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_scripts_api_client_id",
                table: "scripts",
                column: "api_client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_scripts_app_id",
                table: "scripts",
                column: "app_id");

            migrationBuilder.CreateIndex(
                name: "ix_scripts_current_version_id",
                table: "scripts",
                column: "current_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_scripts_system_user_id",
                table: "scripts",
                column: "system_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_scripts_tenant_id_key",
                table: "scripts",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_scripts_tenant_id_next_run_at",
                table: "scripts",
                columns: new[] { "tenant_id", "next_run_at" },
                filter: "schedule_kind <> 'None'");

            migrationBuilder.AddForeignKey(
                name: "fk_script_runs_script_versions_version_id",
                table: "script_runs",
                column: "version_id",
                principalTable: "script_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_script_runs_scripts_script_id",
                table: "script_runs",
                column: "script_id",
                principalTable: "scripts",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_script_secrets_scripts_script_id",
                table: "script_secrets",
                column: "script_id",
                principalTable: "scripts",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_script_versions_scripts_script_id",
                table: "script_versions",
                column: "script_id",
                principalTable: "scripts",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // Task X1: tenants with script runs queued or schedules due (ids and slugs only).
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_script_due_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND (EXISTS (
                            SELECT 1 FROM public.scripts s
                            WHERE s.tenant_id = t.id AND s.active AND s.current_version_id IS NOT NULL
                              AND s.schedule_kind <> 'None' AND s.next_run_at <= now()
                              AND (s.lease_until IS NULL OR s.lease_until < now()))
                        OR EXISTS (
                            SELECT 1 FROM public.script_runs r
                            WHERE r.tenant_id = t.id AND r.status = 'Queued' AND r.next_attempt_at <= now()
                              AND (r.lease_until IS NULL OR r.lease_until < now())))
                $$;
                """);

            // Runs are kept 30 days; queued runs are never removed. Runs a stopped worker or API left
            // running (their token long expired) are ended as interrupted.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_purge_script_runs(p_before timestamptz)
                RETURNS bigint
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                DECLARE
                    v_count bigint;
                BEGIN
                    UPDATE public.script_runs SET status = 'Failed', code = 'interrupted', finished_at = now(),
                        token_prefix = NULL, token_hash = NULL, token_expires_at = NULL, lease_until = NULL
                    WHERE status = 'Running' AND started_at < now() - interval '10 minutes';
                    DELETE FROM public.script_runs WHERE status IN ('Succeeded', 'Failed') AND created_at < p_before;
                    GET DIAGNOSTICS v_count = ROW_COUNT;
                    RETURN v_count;
                END;
                $$;
                """);
        }

        private static readonly string[] Tables = ["scripts", "script_versions", "script_secrets", "script_runs"];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION zelvo_purge_script_runs(timestamptz);
                DROP FUNCTION zelvo_script_due_tenants();
                """);
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropForeignKey(
                name: "fk_scripts_script_versions_current_version_id",
                table: "scripts");

            migrationBuilder.DropTable(
                name: "script_runs");

            migrationBuilder.DropTable(
                name: "script_secrets");

            migrationBuilder.DropTable(
                name: "script_versions");

            migrationBuilder.DropTable(
                name: "scripts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_clients_credentials",
                table: "api_clients");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_clients_kind",
                table: "api_clients");

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_clients_credentials",
                table: "api_clients",
                sql: "(kind = 'ApiKey' AND key_prefix IS NOT NULL AND key_hash IS NOT NULL AND keycloak_client_id IS NULL) OR (kind = 'OAuthClient' AND key_prefix IS NULL AND key_hash IS NULL AND keycloak_client_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_clients_kind",
                table: "api_clients",
                sql: "kind IN ('ApiKey', 'OAuthClient')");
        }
    }
}
