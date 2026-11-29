using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <summary>
    /// Task P2 (module 25): customer voice themes with their complaints and suggestions, the
    /// continual improvement register (CSI-000123) with its links and number series, all under
    /// row-level security; the register's PDF export kind and the improvement dashboard for
    /// scheduled reports; and the function the theme job uses to find tenants with themes on.
    /// </summary>
    public partial class ContinualImprovement : Migration
    {
        private static readonly string[] Tables = ["voice_themes", "voice_theme_records", "improvement_items", "improvement_item_tickets", "improvement_number_sequences"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports");

            migrationBuilder.CreateTable(
                name: "improvement_number_sequences",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_value = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_improvement_number_sequences", x => x.tenant_id);
                    table.ForeignKey(
                        name: "fk_improvement_number_sequences_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "voice_themes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    confidence = table.Column<int>(type: "integer", nullable: true),
                    ai_call_id = table.Column<long>(type: "bigint", nullable: true),
                    record_count = table.Column<int>(type: "integer", nullable: false),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    edited_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    merged_into_id = table.Column<Guid>(type: "uuid", nullable: true),
                    dismiss_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    description_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_voice_themes", x => x.id);
                    table.CheckConstraint("ck_voice_themes_confidence", "confidence IS NULL OR confidence BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_voice_themes_count", "record_count >= 0");
                    table.CheckConstraint("ck_voice_themes_dismissed", "status <> 'Dismissed' OR length(btrim(dismiss_reason)) > 0");
                    table.CheckConstraint("ck_voice_themes_merged", "(status = 'Merged') = (merged_into_id IS NOT NULL)");
                    table.CheckConstraint("ck_voice_themes_status", "status IN ('Open', 'Dismissed', 'Merged', 'NotConfirmed')");
                    table.CheckConstraint("ck_voice_themes_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                    table.ForeignKey(
                        name: "fk_voice_themes_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_voice_themes_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_voice_themes_users_edited_by_id",
                        column: x => x.edited_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_voice_themes_voice_themes_merged_into_id",
                        column: x => x.merged_into_id,
                        principalTable: "voice_themes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "improvement_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    theme_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rejection_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    benefit_achieved_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    benefit_achieved_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    benefit_expected_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    benefit_expected_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    description_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    description_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_improvement_items", x => x.id);
                    table.CheckConstraint("ck_improvement_items_done", "(status = 'Done') = (completed_at IS NOT NULL)");
                    table.CheckConstraint("ck_improvement_items_rejected", "status <> 'Rejected' OR length(btrim(rejection_reason)) > 0");
                    table.CheckConstraint("ck_improvement_items_sequence", "sequence >= 1");
                    table.CheckConstraint("ck_improvement_items_source", "source IN ('Theme', 'Suggestion', 'Complaint', 'Problem', 'Review', 'Survey', 'Manual')");
                    table.CheckConstraint("ck_improvement_items_status", "status IN ('Proposed', 'Approved', 'InProgress', 'Done', 'Rejected')");
                    table.CheckConstraint("ck_improvement_items_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                    table.ForeignKey(
                        name: "fk_improvement_items_support_groups_owner_group_id",
                        column: x => x.owner_group_id,
                        principalTable: "support_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_improvement_items_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_improvement_items_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_improvement_items_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_improvement_items_voice_themes_theme_id",
                        column: x => x.theme_id,
                        principalTable: "voice_themes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "voice_theme_records",
                columns: table => new
                {
                    theme_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_voice_theme_records", x => new { x.theme_id, x.ticket_id });
                    table.ForeignKey(
                        name: "fk_voice_theme_records_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_voice_theme_records_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_voice_theme_records_voice_themes_theme_id",
                        column: x => x.theme_id,
                        principalTable: "voice_themes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "improvement_item_tickets",
                columns: table => new
                {
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    linked_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_improvement_item_tickets", x => new { x.item_id, x.ticket_id });
                    table.ForeignKey(
                        name: "fk_improvement_item_tickets_improvement_items_item_id",
                        column: x => x.item_id,
                        principalTable: "improvement_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_improvement_item_tickets_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_improvement_item_tickets_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_improvement_item_tickets_users_linked_by_id",
                        column: x => x.linked_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports",
                sql: "kind IN ('Incident', 'ServiceRequest', 'Report', 'AssetLabels', 'ImprovementRegister')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports",
                sql: "(kind IN ('Report', 'AssetLabels', 'ImprovementRegister')) = (entity_id IS NULL AND parameters IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_item_tickets_linked_by_id",
                table: "improvement_item_tickets",
                column: "linked_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_item_tickets_tenant_id_ticket_id",
                table: "improvement_item_tickets",
                columns: new[] { "tenant_id", "ticket_id" });

            migrationBuilder.CreateIndex(
                name: "ix_improvement_item_tickets_ticket_id",
                table: "improvement_item_tickets",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_created_by_id",
                table: "improvement_items",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_owner_group_id",
                table: "improvement_items",
                column: "owner_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_owner_id",
                table: "improvement_items",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_tenant_id_number",
                table: "improvement_items",
                columns: new[] { "tenant_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_tenant_id_sequence",
                table: "improvement_items",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_tenant_id_status_target_date",
                table: "improvement_items",
                columns: new[] { "tenant_id", "status", "target_date" });

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_theme_id",
                table: "improvement_items",
                column: "theme_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_theme_records_tenant_id_ticket_id",
                table: "voice_theme_records",
                columns: new[] { "tenant_id", "ticket_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_voice_theme_records_ticket_id",
                table: "voice_theme_records",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_themes_decided_by_id",
                table: "voice_themes",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_themes_edited_by_id",
                table: "voice_themes",
                column: "edited_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_themes_merged_into_id",
                table: "voice_themes",
                column: "merged_into_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_themes_tenant_id_status_record_count",
                table: "voice_themes",
                columns: new[] { "tenant_id", "status", "record_count" });

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The theme job looks at active tenants unless themes are turned off.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_voice_theme_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND NOT EXISTS (
                        SELECT 1 FROM public.tenant_settings s
                        WHERE s.tenant_id = t.id AND s.key = 'improvement.themes'
                          AND NOT coalesce((s.value ->> 'enabled')::boolean, true))
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_voice_theme_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropTable(
                name: "improvement_item_tickets");

            migrationBuilder.DropTable(
                name: "improvement_number_sequences");

            migrationBuilder.DropTable(
                name: "voice_theme_records");

            migrationBuilder.DropTable(
                name: "improvement_items");

            migrationBuilder.DropTable(
                name: "voice_themes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports",
                sql: "kind IN ('Incident', 'ServiceRequest', 'Report', 'AssetLabels')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports",
                sql: "(kind IN ('Report', 'AssetLabels')) = (entity_id IS NULL AND parameters IS NOT NULL)");
        }
    }
}
