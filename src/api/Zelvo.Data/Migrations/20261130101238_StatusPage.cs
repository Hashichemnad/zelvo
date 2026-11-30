using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class StatusPage : Migration
    {
        private static readonly string[] Tables = ["status_components", "status_incidents", "status_incident_updates"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "status_components",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    configuration_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status_changed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    suggested_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    suggested_by_ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    suggested_by_alert_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    suggested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dismissed_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    description_en = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    group_ar = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    group_en = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    name_en = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_components", x => x.id);
                    table.CheckConstraint("ck_status_components_dismissed", "dismissed_status IS NULL OR dismissed_status IN ('Operational', 'Degraded', 'PartialOutage', 'MajorOutage', 'Maintenance')");
                    table.CheckConstraint("ck_status_components_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
                    table.CheckConstraint("ck_status_components_status", "status IN ('Operational', 'Degraded', 'PartialOutage', 'MajorOutage', 'Maintenance')");
                    table.CheckConstraint("ck_status_components_suggested", "suggested_status IS NULL OR suggested_status IN ('Operational', 'Degraded', 'PartialOutage', 'MajorOutage', 'Maintenance')");
                    table.ForeignKey(
                        name: "fk_status_components_configuration_items_configuration_item_id",
                        column: x => x.configuration_item_id,
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_status_components_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_status_components_tickets_suggested_by_ticket_id",
                        column: x => x.suggested_by_ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_status_components_users_status_changed_by_id",
                        column: x => x.status_changed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "status_incidents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    impact = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    component_ids = table.Column<string>(type: "jsonb", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scheduled_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    scheduled_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_incidents", x => x.id);
                    table.CheckConstraint("ck_status_incidents_components", "jsonb_typeof(component_ids) = 'array'");
                    table.CheckConstraint("ck_status_incidents_impact", "impact IN ('Operational', 'Degraded', 'PartialOutage', 'MajorOutage', 'Maintenance')");
                    table.CheckConstraint("ck_status_incidents_kind", "kind IN ('Incident', 'Maintenance')");
                    table.CheckConstraint("ck_status_incidents_schedule", "scheduled_end IS NULL OR scheduled_start IS NULL OR scheduled_end > scheduled_start");
                    table.CheckConstraint("ck_status_incidents_state", "state IN ('Investigating', 'Identified', 'Monitoring', 'Resolved', 'Scheduled', 'InProgress', 'Completed')");
                    table.CheckConstraint("ck_status_incidents_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                    table.ForeignKey(
                        name: "fk_status_incidents_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_status_incidents_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_status_incidents_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "status_incident_updates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status_incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    major_incident_update_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    body_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    body_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_incident_updates", x => x.id);
                    table.CheckConstraint("ck_status_incident_updates_body", "coalesce(length(btrim(body_en)), 0) + coalesce(length(btrim(body_ar)), 0) > 0");
                    table.CheckConstraint("ck_status_incident_updates_state", "state IN ('Investigating', 'Identified', 'Monitoring', 'Resolved', 'Scheduled', 'InProgress', 'Completed')");
                    table.ForeignKey(
                        name: "fk_status_incident_updates_major_incident_updates_major_incide",
                        column: x => x.major_incident_update_id,
                        principalTable: "major_incident_updates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_status_incident_updates_status_incidents_status_incident_id",
                        column: x => x.status_incident_id,
                        principalTable: "status_incidents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_status_incident_updates_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_status_incident_updates_users_posted_by_id",
                        column: x => x.posted_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_status_components_configuration_item_id",
                table: "status_components",
                column: "configuration_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_components_status_changed_by_id",
                table: "status_components",
                column: "status_changed_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_components_suggested_by_ticket_id",
                table: "status_components",
                column: "suggested_by_ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_components_tenant_id_configuration_item_id",
                table: "status_components",
                columns: new[] { "tenant_id", "configuration_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_status_components_tenant_id_sort_order",
                table: "status_components",
                columns: new[] { "tenant_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_status_incident_updates_major_incident_update_id",
                table: "status_incident_updates",
                column: "major_incident_update_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_incident_updates_posted_by_id",
                table: "status_incident_updates",
                column: "posted_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_incident_updates_status_incident_id_posted_at",
                table: "status_incident_updates",
                columns: new[] { "status_incident_id", "posted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_status_incident_updates_tenant_id",
                table: "status_incident_updates",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_incidents_created_by_id",
                table: "status_incidents",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_incidents_tenant_id_resolved_at",
                table: "status_incidents",
                columns: new[] { "tenant_id", "resolved_at" });

            migrationBuilder.CreateIndex(
                name: "ix_status_incidents_ticket_id",
                table: "status_incidents",
                column: "ticket_id");

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The status job looks only at tenants with components on their status page.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_status_page_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.status_components c WHERE c.tenant_id = t.id)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_status_page_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropTable(
                name: "status_components");

            migrationBuilder.DropTable(
                name: "status_incident_updates");

            migrationBuilder.DropTable(
                name: "status_incidents");
        }
    }
}
