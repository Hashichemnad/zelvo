using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class Runbooks : Migration
    {
        private static readonly string[] Tables = ["runbooks", "runbook_number_sequences", "runbook_versions", "runbook_runs", "runbook_run_steps"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "runbook_number_sequences",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_value = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runbook_number_sequences", x => x.tenant_id);
                    table.ForeignKey(
                        name: "fk_runbook_number_sequences_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "runbook_run_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    phase = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    step_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    request = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    output = table.Column<string>(type: "jsonb", nullable: true),
                    external_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    script_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runbook_run_steps", x => x.id);
                    table.CheckConstraint("ck_runbook_run_steps_phase", "phase IN ('Forward', 'Rollback')");
                    table.CheckConstraint("ck_runbook_run_steps_status", "status IN ('Pending', 'Running', 'Waiting', 'WaitingForPerson', 'Succeeded', 'Failed', 'Skipped')");
                    table.ForeignKey(
                        name: "fk_runbook_run_steps_script_runs_script_run_id",
                        column: x => x.script_run_id,
                        principalTable: "script_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_run_steps_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "runbook_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    runbook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dry_run = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    alert_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    configuration_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    change_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owns_change = table.Column<bool>(type: "boolean", nullable: false),
                    input = table.Column<string>(type: "jsonb", nullable: false),
                    working = table.Column<string>(type: "jsonb", nullable: true),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stop_requested_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runbook_runs", x => x.id);
                    table.CheckConstraint("ck_runbook_runs_finished", "(status IN ('Succeeded', 'Failed', 'RolledBack', 'Stopped')) = (finished_at IS NOT NULL)");
                    table.CheckConstraint("ck_runbook_runs_input", "jsonb_typeof(input) = 'object'");
                    table.CheckConstraint("ck_runbook_runs_status", "status IN ('Queued', 'Running', 'WaitingForPerson', 'RollingBack', 'Succeeded', 'Failed', 'RolledBack', 'Stopped')");
                    table.CheckConstraint("ck_runbook_runs_trigger", "trigger IN ('Manual', 'DryRun')");
                    table.CheckConstraint("ck_runbook_runs_working", "finished_at IS NULL OR working IS NULL");
                    table.ForeignKey(
                        name: "fk_runbook_runs_alert_groups_alert_group_id",
                        column: x => x.alert_group_id,
                        principalTable: "alert_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_runs_configuration_items_configuration_item_id",
                        column: x => x.configuration_item_id,
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_runs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_runbook_runs_tickets_change_id",
                        column: x => x.change_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_runs_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_runs_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "runbook_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    runbook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    class_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'"),
                    item_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'"),
                    group_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'"),
                    inputs = table.Column<string>(type: "jsonb", nullable: false),
                    steps = table.Column<string>(type: "jsonb", nullable: false),
                    changes_systems = table.Column<bool>(type: "boolean", nullable: false),
                    change_template_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proposed_risk = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    risk = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("pk_runbook_versions", x => x.id);
                    table.CheckConstraint("ck_runbook_versions_approved", "(state IN ('Approved', 'Superseded')) = (approved_at IS NOT NULL AND risk IS NOT NULL)");
                    table.CheckConstraint("ck_runbook_versions_inputs", "jsonb_typeof(inputs) = 'array'");
                    table.CheckConstraint("ck_runbook_versions_proposed_risk", "proposed_risk IN ('Low', 'Medium', 'High')");
                    table.CheckConstraint("ck_runbook_versions_risk", "risk IS NULL OR risk IN ('Low', 'Medium', 'High')");
                    table.CheckConstraint("ck_runbook_versions_source", "source IN ('Manual', 'ConnectorPackage')");
                    table.CheckConstraint("ck_runbook_versions_state", "state IN ('Draft', 'Approved', 'Superseded', 'Discarded')");
                    table.CheckConstraint("ck_runbook_versions_steps", "jsonb_typeof(steps) = 'array'");
                    table.ForeignKey(
                        name: "fk_runbook_versions_change_templates_change_template_id",
                        column: x => x.change_template_id,
                        principalTable: "change_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_versions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "runbooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    current_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    system_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_run_number = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("pk_runbooks", x => x.id);
                    table.CheckConstraint("ck_runbooks_key", "key ~ '^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$'");
                    table.ForeignKey(
                        name: "fk_runbooks_runbook_versions_current_version_id",
                        column: x => x.current_version_id,
                        principalTable: "runbook_versions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_runbooks_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_runbooks_users_system_user_id",
                        column: x => x.system_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_runbook_run_steps_run_id_phase_position",
                table: "runbook_run_steps",
                columns: new[] { "run_id", "phase", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runbook_run_steps_script_run_id",
                table: "runbook_run_steps",
                column: "script_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_run_steps_tenant_id",
                table: "runbook_run_steps",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_alert_group_id",
                table: "runbook_runs",
                column: "alert_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_change_id",
                table: "runbook_runs",
                column: "change_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_configuration_item_id_created_at",
                table: "runbook_runs",
                columns: new[] { "configuration_item_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_requested_by_id",
                table: "runbook_runs",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_runbook_id_created_at",
                table: "runbook_runs",
                columns: new[] { "runbook_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_tenant_id_created_at",
                table: "runbook_runs",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_tenant_id_next_attempt_at",
                table: "runbook_runs",
                columns: new[] { "tenant_id", "next_attempt_at" },
                filter: "next_attempt_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_tenant_id_number",
                table: "runbook_runs",
                columns: new[] { "tenant_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_ticket_id",
                table: "runbook_runs",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_version_id",
                table: "runbook_runs",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_versions_change_template_id",
                table: "runbook_versions",
                column: "change_template_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_versions_one_draft",
                table: "runbook_versions",
                column: "runbook_id",
                unique: true,
                filter: "state = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_versions_runbook_id",
                table: "runbook_versions",
                column: "runbook_id",
                unique: true,
                filter: "state = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_versions_runbook_id_number",
                table: "runbook_versions",
                columns: new[] { "runbook_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runbook_versions_tenant_id",
                table: "runbook_versions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbooks_current_version_id",
                table: "runbooks",
                column: "current_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbooks_system_user_id",
                table: "runbooks",
                column: "system_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbooks_tenant_id_key",
                table: "runbooks",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runbooks_tenant_id_sequence",
                table: "runbooks",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_runbook_run_steps_runbook_runs_run_id",
                table: "runbook_run_steps",
                column: "run_id",
                principalTable: "runbook_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_runbook_runs_runbook_versions_version_id",
                table: "runbook_runs",
                column: "version_id",
                principalTable: "runbook_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_runbook_runs_runbooks_runbook_id",
                table: "runbook_runs",
                column: "runbook_id",
                principalTable: "runbooks",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_runbook_versions_runbooks_runbook_id",
                table: "runbook_versions",
                column: "runbook_id",
                principalTable: "runbooks",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The runbook job looks only at tenants with runs that are due.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_runbook_due_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.runbook_runs r WHERE r.tenant_id = t.id AND r.next_attempt_at <= now())
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_runbook_due_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropForeignKey(
                name: "fk_runbooks_runbook_versions_current_version_id",
                table: "runbooks");

            migrationBuilder.DropTable(
                name: "runbook_number_sequences");

            migrationBuilder.DropTable(
                name: "runbook_run_steps");

            migrationBuilder.DropTable(
                name: "runbook_runs");

            migrationBuilder.DropTable(
                name: "runbook_versions");

            migrationBuilder.DropTable(
                name: "runbooks");
        }
    }
}
