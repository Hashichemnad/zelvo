using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class EventManagement : Migration
    {
        private static readonly string[] Tables = ["alert_groups", "event_rules", "alert_inbox"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // E7's per-source settings move into an equal event rule per source (task N1): kept aside first.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE zelvo_n1_sources ON COMMIT DROP AS
                    SELECT id, tenant_id, name, category_id, group_id, location_id, resolve_on_clear,
                           row_number() OVER (PARTITION BY tenant_id ORDER BY created_at, id) AS position
                    FROM monitoring_sources;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_tickets_ticket_id",
                table: "monitoring_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_sources_categories_category_id",
                table: "monitoring_sources");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_sources_locations_location_id",
                table: "monitoring_sources");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_sources_support_groups_group_id",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_sources_category_id",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_sources_group_id",
                table: "monitoring_sources");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_sources_format",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_source_id_key",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_state",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "category_id",
                table: "monitoring_sources");

            migrationBuilder.DropColumn(
                name: "group_id",
                table: "monitoring_sources");

            migrationBuilder.DropColumn(
                name: "resolve_on_clear",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_sources_location_id",
                table: "monitoring_sources");

            migrationBuilder.DropColumn(
                name: "location_id",
                table: "monitoring_sources");

            migrationBuilder.AddColumn<Guid>(
                name: "mailbox_id",
                table: "monitoring_sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_sources_mailbox_id",
                table: "monitoring_sources",
                column: "mailbox_id");

            migrationBuilder.AlterColumn<Guid>(
                name: "ticket_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "ci_match",
                table: "monitoring_alerts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cleared_at",
                table: "monitoring_alerts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "configuration_item_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "monitoring_alerts",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "flap_count",
                table: "monitoring_alerts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "host",
                table: "monitoring_alerts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ip_address",
                table: "monitoring_alerts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "labels",
                table: "monitoring_alerts",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "resource_id",
                table: "monitoring_alerts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "severity",
                table: "monitoring_alerts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Medium");

            migrationBuilder.AddColumn<string>(
                name: "severity_text",
                table: "monitoring_alerts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "summary",
                table: "monitoring_alerts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "purpose",
                table: "mailboxes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Tickets");

            migrationBuilder.CreateTable(
                name: "alert_inbox",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    alerts = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_inbox", x => x.id);
                    table.CheckConstraint("ck_alert_inbox_alerts", "jsonb_typeof(alerts) = 'array'");
                    table.ForeignKey(
                        name: "fk_alert_inbox_monitoring_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "monitoring_sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_alert_inbox_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    match = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    conditions = table.Column<string>(type: "jsonb", nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: true),
                    recipients = table.Column<string>(type: "jsonb", nullable: false),
                    close_on_clear = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    name_ar = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    name_en = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_rules", x => x.id);
                    table.CheckConstraint("ck_event_rules_action", "action IN ('CreateIncident', 'AddToIncident', 'Notify', 'Ignore')");
                    table.CheckConstraint("ck_event_rules_conditions", "jsonb_typeof(conditions) = 'array'");
                    table.CheckConstraint("ck_event_rules_match", "match IN ('All', 'Any')");
                    table.CheckConstraint("ck_event_rules_priority", "priority IS NULL OR priority BETWEEN 1 AND 5");
                    table.CheckConstraint("ck_event_rules_recipients", "jsonb_typeof(recipients) = 'array'");
                    table.ForeignKey(
                        name: "fk_event_rules_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_rules_locations_location_id",
                        column: x => x.location_id,
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_rules_support_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "support_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_rules_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    root_configuration_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    host = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    close_on_clear = table.Column<bool>(type: "boolean", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_alert_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cleared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    acknowledge_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_groups", x => x.id);
                    table.CheckConstraint("ck_alert_groups_outcome", "outcome IN ('Unmatched', 'Incident', 'Waiting', 'Notified', 'Ignored', 'Suppressed')");
                    table.CheckConstraint("ck_alert_groups_severity", "severity IN ('Critical', 'High', 'Medium', 'Low', 'Info')");
                    table.CheckConstraint("ck_alert_groups_state", "state IN ('Open', 'Acknowledged', 'Cleared')");
                    table.ForeignKey(
                        name: "fk_alert_groups_configuration_items_root_configuration_item_id",
                        column: x => x.root_configuration_item_id,
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_alert_groups_event_rules_rule_id",
                        column: x => x.rule_id,
                        principalTable: "event_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_alert_groups_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_alert_groups_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_alert_groups_users_acknowledged_by_id",
                        column: x => x.acknowledged_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.DropCheckConstraint(
                name: "ck_inbound_emails_outcome",
                table: "inbound_emails");

            migrationBuilder.AddColumn<int>(
                name: "impact",
                table: "monitoring_alerts",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "urgency",
                table: "monitoring_alerts",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_levels",
                table: "monitoring_alerts",
                sql: "impact BETWEEN 1 AND 3 AND urgency BETWEEN 1 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "ck_inbound_emails_outcome",
                table: "inbound_emails",
                sql: "outcome IN ('Created', 'Added', 'FollowUp', 'Rejected', 'Ignored', 'Failed', 'Alert')");

            migrationBuilder.Sql("""
                UPDATE monitoring_alerts SET state = 'Cleared', cleared_at = last_seen_at WHERE state = 'Resolved';
                UPDATE monitoring_alerts a SET summary = left(t.title, 200)
                    FROM tickets t WHERE t.id = a.ticket_id AND a.summary = '';

                INSERT INTO event_rules (id, tenant_id, position, active, match, conditions, action, group_id, category_id, location_id,
                                         priority, recipients, close_on_clear, created_at, updated_at, name_en, name_ar)
                SELECT gen_random_uuid(), s.tenant_id, s.position::int, true, 'All',
                       jsonb_build_array(jsonb_build_object('field', 'source', 'op', 'in', 'value', jsonb_build_array(s.id::text))),
                       'CreateIncident', s.group_id, s.category_id, s.location_id, NULL, '[]'::jsonb, s.resolve_on_clear, now(), now(),
                       left('Alerts of ' || s.name, 150), left('تنبيهات ' || s.name, 150)
                FROM zelvo_n1_sources s;

                -- Existing alerts each become their own group with their incident.
                CREATE TEMP TABLE zelvo_n1_groups ON COMMIT DROP AS
                    SELECT a.id AS alert_id, gen_random_uuid() AS group_id FROM monitoring_alerts a;
                INSERT INTO alert_groups (id, tenant_id, title, severity, state, outcome, rule_id, ticket_id, close_on_clear, opened_at, last_alert_at, cleared_at)
                SELECT g.group_id, a.tenant_id, CASE WHEN a.summary = '' THEN 'alert' ELSE a.summary END, a.severity,
                       CASE WHEN a.state = 'Cleared' THEN 'Cleared' ELSE 'Open' END, 'Incident',
                       (SELECT r.id FROM event_rules r WHERE r.tenant_id = a.tenant_id AND r.conditions @> jsonb_build_array(jsonb_build_object('value', jsonb_build_array(a.source_id::text))) LIMIT 1),
                       a.ticket_id, COALESCE(src.resolve_on_clear, false), a.first_seen_at, a.last_seen_at, a.cleared_at
                FROM zelvo_n1_groups g JOIN monitoring_alerts a ON a.id = g.alert_id LEFT JOIN zelvo_n1_sources src ON src.id = a.source_id;
                UPDATE monitoring_alerts a SET group_id = g.group_id FROM zelvo_n1_groups g WHERE g.alert_id = a.id;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_sources_format",
                table: "monitoring_sources",
                sql: "format IN ('Alertmanager', 'Generic', 'Email', 'Api')");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_configuration_item_id",
                table: "monitoring_alerts",
                column: "configuration_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_group_id",
                table: "monitoring_alerts",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_source_id_key",
                table: "monitoring_alerts",
                columns: new[] { "source_id", "key" },
                unique: true,
                filter: "state <> 'Cleared'");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_source_id_key_cleared_at",
                table: "monitoring_alerts",
                columns: new[] { "source_id", "key", "cleared_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_ci_match",
                table: "monitoring_alerts",
                sql: "ci_match IN ('None', 'Linked', 'Ambiguous')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_labels",
                table: "monitoring_alerts",
                sql: "jsonb_typeof(labels) = 'object'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_severity",
                table: "monitoring_alerts",
                sql: "severity IN ('Critical', 'High', 'Medium', 'Low', 'Info')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_state",
                table: "monitoring_alerts",
                sql: "state IN ('Firing', 'Acknowledged', 'Cleared', 'Suppressed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_mailboxes_purpose",
                table: "mailboxes",
                sql: "purpose IN ('Tickets', 'Alerts')");

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_acknowledged_by_id",
                table: "alert_groups",
                column: "acknowledged_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_root_configuration_item_id",
                table: "alert_groups",
                column: "root_configuration_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_rule_id",
                table: "alert_groups",
                column: "rule_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_tenant_id_state_last_alert_at",
                table: "alert_groups",
                columns: new[] { "tenant_id", "state", "last_alert_at" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_ticket_id",
                table: "alert_groups",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_inbox_source_id",
                table: "alert_inbox",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_inbox_tenant_id_processed_at_id",
                table: "alert_inbox",
                columns: new[] { "tenant_id", "processed_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_event_rules_category_id",
                table: "event_rules",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_rules_group_id",
                table: "event_rules",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_rules_location_id",
                table: "event_rules",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_rules_tenant_id_position",
                table: "event_rules",
                columns: new[] { "tenant_id", "position" });

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_alert_groups_group_id",
                table: "monitoring_alerts",
                column: "group_id",
                principalTable: "alert_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_configuration_items_configuration_item_id",
                table: "monitoring_alerts",
                column: "configuration_item_id",
                principalTable: "configuration_items",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_tickets_ticket_id",
                table: "monitoring_alerts",
                column: "ticket_id",
                principalTable: "tickets",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_sources_mailboxes_mailbox_id",
                table: "monitoring_sources",
                column: "mailbox_id",
                principalTable: "mailboxes",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The event job looks only at tenants with alerts to read from emails, open alerts or cleared alerts to remove.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_event_job_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND (
                        EXISTS (SELECT 1 FROM public.alert_inbox i WHERE i.tenant_id = t.id AND i.processed_at IS NULL)
                        OR EXISTS (SELECT 1 FROM public.monitoring_alerts a WHERE a.tenant_id = t.id))
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_event_job_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.Sql("DELETE FROM monitoring_alerts WHERE state IN ('Acknowledged', 'Suppressed') OR ticket_id IS NULL; UPDATE monitoring_alerts SET state = 'Resolved' WHERE state = 'Cleared';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_levels",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_inbound_emails_outcome",
                table: "inbound_emails");

            migrationBuilder.DropColumn(
                name: "impact",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "urgency",
                table: "monitoring_alerts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_inbound_emails_outcome",
                table: "inbound_emails",
                sql: "outcome IN ('Created', 'Added', 'FollowUp', 'Rejected', 'Ignored', 'Failed')");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_alert_groups_group_id",
                table: "monitoring_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_configuration_items_configuration_item_id",
                table: "monitoring_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_tickets_ticket_id",
                table: "monitoring_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_sources_mailboxes_mailbox_id",
                table: "monitoring_sources");

            migrationBuilder.DropTable(
                name: "alert_groups");

            migrationBuilder.DropTable(
                name: "alert_inbox");

            migrationBuilder.DropTable(
                name: "event_rules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_sources_format",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_configuration_item_id",
                table: "monitoring_alerts");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_group_id",
                table: "monitoring_alerts");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_source_id_key",
                table: "monitoring_alerts");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_source_id_key_cleared_at",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_ci_match",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_labels",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_severity",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_monitoring_alerts_state",
                table: "monitoring_alerts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mailboxes_purpose",
                table: "mailboxes");

            migrationBuilder.DropColumn(
                name: "ci_match",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "cleared_at",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "configuration_item_id",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "description",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "flap_count",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "group_id",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "host",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "ip_address",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "labels",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "resource_id",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "severity",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "severity_text",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "summary",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "purpose",
                table: "mailboxes");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_sources_mailbox_id",
                table: "monitoring_sources");

            migrationBuilder.DropColumn(
                name: "mailbox_id",
                table: "monitoring_sources");

            migrationBuilder.AddColumn<Guid>(
                name: "location_id",
                table: "monitoring_sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_sources_location_id",
                table: "monitoring_sources",
                column: "location_id");

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                table: "monitoring_sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "monitoring_sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "resolve_on_clear",
                table: "monitoring_sources",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<Guid>(
                name: "ticket_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_sources_category_id",
                table: "monitoring_sources",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_sources_group_id",
                table: "monitoring_sources",
                column: "group_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_sources_format",
                table: "monitoring_sources",
                sql: "format IN ('Alertmanager', 'Generic')");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_source_id_key",
                table: "monitoring_alerts",
                columns: new[] { "source_id", "key" },
                unique: true,
                filter: "state = 'Firing'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_monitoring_alerts_state",
                table: "monitoring_alerts",
                sql: "state IN ('Firing', 'Resolved')");

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_tickets_ticket_id",
                table: "monitoring_alerts",
                column: "ticket_id",
                principalTable: "tickets",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_sources_categories_category_id",
                table: "monitoring_sources",
                column: "category_id",
                principalTable: "categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_sources_locations_location_id",
                table: "monitoring_sources",
                column: "location_id",
                principalTable: "locations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_sources_support_groups_group_id",
                table: "monitoring_sources",
                column: "group_id",
                principalTable: "support_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
