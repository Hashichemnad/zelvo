using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class RunbookAutomaticRuns : Migration
    {
        private static readonly string[] Tables = ["runbook_signals", "runbook_suggestions"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_finished",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_status",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_trigger",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_event_rules_action",
                table: "event_rules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_alert_groups_outcome",
                table: "alert_groups");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "automatic_paused_at",
                table: "runbooks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "automatic_paused_by_id",
                table: "runbooks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "automatic_resumed_at",
                table: "runbooks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "has_triggers",
                table: "runbooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "automatic",
                table: "runbook_versions",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<Guid>(
                name: "preview_run_id",
                table: "runbook_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "rule_id",
                table: "runbook_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "verify_until",
                table: "runbook_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approver_group_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "runbook_run_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "runbook_id",
                table: "event_rules",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "runbook_signals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    alert_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    runbook_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runbook_signals", x => x.id);
                    table.CheckConstraint("ck_runbook_signals_kind", "kind IN ('AlertGroup', 'Incident', 'EventRule', 'WorkflowRule')");
                    table.ForeignKey(
                        name: "fk_runbook_signals_alert_groups_alert_group_id",
                        column: x => x.alert_group_id,
                        principalTable: "alert_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_signals_runbooks_runbook_id",
                        column: x => x.runbook_id,
                        principalTable: "runbooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_signals_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_runbook_signals_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "runbook_suggestions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    runbook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    alert_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    inputs = table.Column<string>(type: "jsonb", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    confidence = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ai_call_id = table.Column<long>(type: "bigint", nullable: true),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runbook_suggestions", x => x.id);
                    table.CheckConstraint("ck_runbook_suggestions_confidence", "confidence BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_runbook_suggestions_inputs", "jsonb_typeof(inputs) = 'object'");
                    table.CheckConstraint("ck_runbook_suggestions_state", "state IN ('Open', 'Used', 'Dismissed')");
                    table.CheckConstraint("ck_runbook_suggestions_subject", "ticket_id IS NOT NULL OR alert_group_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_alert_groups_alert_group_id",
                        column: x => x.alert_group_id,
                        principalTable: "alert_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_runbook_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "runbook_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_runbook_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "runbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_runbooks_runbook_id",
                        column: x => x.runbook_id,
                        principalTable: "runbooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_runbook_suggestions_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_runbooks_automatic_paused_by_id",
                table: "runbooks",
                column: "automatic_paused_by_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_versions_automatic",
                table: "runbook_versions",
                sql: "jsonb_typeof(automatic) = 'object'");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_runs_preview_run_id",
                table: "runbook_runs",
                column: "preview_run_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_finished",
                table: "runbook_runs",
                sql: "(status IN ('Succeeded', 'Failed', 'RolledBack', 'Stopped', 'Rejected', 'Expired')) = (finished_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_status",
                table: "runbook_runs",
                sql: "status IN ('Queued', 'Running', 'WaitingForPerson', 'RollingBack', 'Succeeded', 'Failed', 'RolledBack', 'Stopped', 'WaitingApproval', 'Verifying', 'Rejected', 'Expired')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_trigger",
                table: "runbook_runs",
                sql: "trigger IN ('Manual', 'DryRun', 'Alert', 'Incident', 'EventRule', 'WorkflowRule', 'Ai')");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_approver_group_id",
                table: "mcp_actions",
                column: "approver_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_runbook_run_id",
                table: "mcp_actions",
                column: "runbook_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_rules_runbook_id",
                table: "event_rules",
                column: "runbook_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_event_rules_action",
                table: "event_rules",
                sql: "action IN ('CreateIncident', 'AddToIncident', 'Notify', 'Ignore', 'RunRunbook')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_alert_groups_outcome",
                table: "alert_groups",
                sql: "outcome IN ('Unmatched', 'Incident', 'Waiting', 'Notified', 'Ignored', 'Suppressed', 'Runbook')");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_signals_alert_group_id",
                table: "runbook_signals",
                column: "alert_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_signals_runbook_id",
                table: "runbook_signals",
                column: "runbook_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_signals_tenant_id_due_at",
                table: "runbook_signals",
                columns: new[] { "tenant_id", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_runbook_signals_ticket_id",
                table: "runbook_signals",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_alert_group_id",
                table: "runbook_suggestions",
                column: "alert_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_decided_by_id",
                table: "runbook_suggestions",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_run_id",
                table: "runbook_suggestions",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_runbook_id",
                table: "runbook_suggestions",
                column: "runbook_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_tenant_id",
                table: "runbook_suggestions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_ticket_id",
                table: "runbook_suggestions",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_runbook_suggestions_version_id",
                table: "runbook_suggestions",
                column: "version_id");

            migrationBuilder.AddForeignKey(
                name: "fk_event_rules_runbooks_runbook_id",
                table: "event_rules",
                column: "runbook_id",
                principalTable: "runbooks",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_runbook_runs_runbook_run_id",
                table: "mcp_actions",
                column: "runbook_run_id",
                principalTable: "runbook_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_support_groups_approver_group_id",
                table: "mcp_actions",
                column: "approver_group_id",
                principalTable: "support_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_runbook_runs_runbook_runs_preview_run_id",
                table: "runbook_runs",
                column: "preview_run_id",
                principalTable: "runbook_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_runbooks_users_automatic_paused_by_id",
                table: "runbooks",
                column: "automatic_paused_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // Task R2: also tenants where something may start a runbook.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION zelvo_runbook_due_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND (EXISTS (SELECT 1 FROM public.runbook_runs r WHERE r.tenant_id = t.id AND r.next_attempt_at <= now())
                           OR EXISTS (SELECT 1 FROM public.runbook_signals s WHERE s.tenant_id = t.id AND s.due_at <= now()))
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION zelvo_runbook_due_tenants()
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
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropForeignKey(
                name: "fk_event_rules_runbooks_runbook_id",
                table: "event_rules");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_runbook_runs_runbook_run_id",
                table: "mcp_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_support_groups_approver_group_id",
                table: "mcp_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_runbook_runs_runbook_runs_preview_run_id",
                table: "runbook_runs");

            migrationBuilder.DropForeignKey(
                name: "fk_runbooks_users_automatic_paused_by_id",
                table: "runbooks");

            migrationBuilder.DropTable(
                name: "runbook_signals");

            migrationBuilder.DropTable(
                name: "runbook_suggestions");

            migrationBuilder.DropIndex(
                name: "ix_runbooks_automatic_paused_by_id",
                table: "runbooks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_versions_automatic",
                table: "runbook_versions");

            migrationBuilder.DropIndex(
                name: "ix_runbook_runs_preview_run_id",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_finished",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_status",
                table: "runbook_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_runbook_runs_trigger",
                table: "runbook_runs");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_approver_group_id",
                table: "mcp_actions");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_runbook_run_id",
                table: "mcp_actions");

            migrationBuilder.DropIndex(
                name: "ix_event_rules_runbook_id",
                table: "event_rules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_event_rules_action",
                table: "event_rules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_alert_groups_outcome",
                table: "alert_groups");

            migrationBuilder.DropColumn(
                name: "automatic_paused_at",
                table: "runbooks");

            migrationBuilder.DropColumn(
                name: "automatic_paused_by_id",
                table: "runbooks");

            migrationBuilder.DropColumn(
                name: "automatic_resumed_at",
                table: "runbooks");

            migrationBuilder.DropColumn(
                name: "has_triggers",
                table: "runbooks");

            migrationBuilder.DropColumn(
                name: "automatic",
                table: "runbook_versions");

            migrationBuilder.DropColumn(
                name: "preview_run_id",
                table: "runbook_runs");

            migrationBuilder.DropColumn(
                name: "rule_id",
                table: "runbook_runs");

            migrationBuilder.DropColumn(
                name: "verify_until",
                table: "runbook_runs");

            migrationBuilder.DropColumn(
                name: "approver_group_id",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "runbook_run_id",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "runbook_id",
                table: "event_rules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_finished",
                table: "runbook_runs",
                sql: "(status IN ('Succeeded', 'Failed', 'RolledBack', 'Stopped')) = (finished_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_status",
                table: "runbook_runs",
                sql: "status IN ('Queued', 'Running', 'WaitingForPerson', 'RollingBack', 'Succeeded', 'Failed', 'RolledBack', 'Stopped')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_runbook_runs_trigger",
                table: "runbook_runs",
                sql: "trigger IN ('Manual', 'DryRun')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_event_rules_action",
                table: "event_rules",
                sql: "action IN ('CreateIncident', 'AddToIncident', 'Notify', 'Ignore')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_alert_groups_outcome",
                table: "alert_groups",
                sql: "outcome IN ('Unmatched', 'Incident', 'Waiting', 'Notified', 'Ignored', 'Suppressed')");
        }
    }
}
