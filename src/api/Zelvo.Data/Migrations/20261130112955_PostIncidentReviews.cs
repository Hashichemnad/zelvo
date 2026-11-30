using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class PostIncidentReviews : Migration
    {
        private static readonly string[] Tables = ["incident_reviews", "review_actions", "review_number_sequences"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports");

            migrationBuilder.AddColumn<Guid>(
                name: "review_id",
                table: "request_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "incident_reviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    timeline = table.Column<string>(type: "jsonb", nullable: false),
                    impact_facts = table.Column<string>(type: "jsonb", nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    ai_call_id = table.Column<long>(type: "bigint", nullable: true),
                    drafted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    drafted_languages = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    return_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    impact_ar = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    impact_en = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    lessons_ar = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    lessons_en = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    root_cause_ar = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    root_cause_en = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    summary_ar = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    summary_en = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incident_reviews", x => x.id);
                    table.CheckConstraint("ck_incident_reviews_approved", "(status = 'Approved') = (approved_at IS NOT NULL)");
                    table.CheckConstraint("ck_incident_reviews_impact_facts", "jsonb_typeof(impact_facts) = 'object'");
                    table.CheckConstraint("ck_incident_reviews_language", "language IN ('en', 'ar')");
                    table.CheckConstraint("ck_incident_reviews_sequence", "sequence >= 1");
                    table.CheckConstraint("ck_incident_reviews_sources", "jsonb_typeof(sources) = 'object'");
                    table.CheckConstraint("ck_incident_reviews_status", "status IN ('Draft', 'InApproval', 'Approved')");
                    table.CheckConstraint("ck_incident_reviews_timeline", "jsonb_typeof(timeline) = 'array'");
                    table.ForeignKey(
                        name: "fk_incident_reviews_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_incident_reviews_tickets_incident_id",
                        column: x => x.incident_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_incident_reviews_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_incident_reviews_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_incident_reviews_users_submitted_by_id",
                        column: x => x.submitted_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "review_number_sequences",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_value = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_review_number_sequences", x => x.tenant_id);
                    table.ForeignKey(
                        name: "fk_review_number_sequences_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "review_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    owner_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    proposed_by_ai = table.Column<bool>(type: "boolean", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    improvement_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    description_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    title_ar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title_en = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_review_actions", x => x.id);
                    table.CheckConstraint("ck_review_actions_kind", "kind IN ('Task', 'Problem', 'Change', 'Improvement')");
                    table.CheckConstraint("ck_review_actions_raised", "state <> 'Raised' OR task_id IS NOT NULL OR ticket_id IS NOT NULL OR improvement_item_id IS NOT NULL");
                    table.CheckConstraint("ck_review_actions_sources", "jsonb_typeof(sources) = 'array'");
                    table.CheckConstraint("ck_review_actions_state", "state IN ('Proposed', 'Raised', 'Dismissed')");
                    table.CheckConstraint("ck_review_actions_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                    table.ForeignKey(
                        name: "fk_review_actions_improvement_items_improvement_item_id",
                        column: x => x.improvement_item_id,
                        principalTable: "improvement_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_review_actions_incident_reviews_review_id",
                        column: x => x.review_id,
                        principalTable: "incident_reviews",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_review_actions_request_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "request_tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_review_actions_support_groups_owner_group_id",
                        column: x => x.owner_group_id,
                        principalTable: "support_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_review_actions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_review_actions_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_review_actions_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_review_actions_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_request_tasks_review_id",
                table: "request_tasks",
                column: "review_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports",
                sql: "kind IN ('Incident', 'ServiceRequest', 'Report', 'AssetLabels', 'ImprovementRegister', 'IncidentReview')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports",
                sql: "(kind IN ('Report', 'AssetLabels', 'ImprovementRegister', 'IncidentReview')) = (entity_id IS NULL AND parameters IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_approved_by_id",
                table: "incident_reviews",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_created_by_id",
                table: "incident_reviews",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_incident_id",
                table: "incident_reviews",
                column: "incident_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_submitted_by_id",
                table: "incident_reviews",
                column: "submitted_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_tenant_id_number",
                table: "incident_reviews",
                columns: new[] { "tenant_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_tenant_id_sequence",
                table: "incident_reviews",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incident_reviews_tenant_id_status",
                table: "incident_reviews",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_decided_by_id",
                table: "review_actions",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_improvement_item_id",
                table: "review_actions",
                column: "improvement_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_owner_group_id",
                table: "review_actions",
                column: "owner_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_owner_id",
                table: "review_actions",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_review_id_position",
                table: "review_actions",
                columns: new[] { "review_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_task_id",
                table: "review_actions",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_tenant_id",
                table: "review_actions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_review_actions_ticket_id",
                table: "review_actions",
                column: "ticket_id");

            migrationBuilder.AddForeignKey(
                name: "fk_request_tasks_incident_reviews_review_id",
                table: "request_tasks",
                column: "review_id",
                principalTable: "incident_reviews",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // Task P1: the review job looks at active tenants whose post-incident reviews are required.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_review_job_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND EXISTS (
                        SELECT 1 FROM public.tenant_settings s
                        WHERE s.tenant_id = t.id AND s.key = 'reviews.settings'
                          AND (s.value ->> 'mode') = 'Required')
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_review_job_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropForeignKey(
                name: "fk_request_tasks_incident_reviews_review_id",
                table: "request_tasks");

            migrationBuilder.DropTable(
                name: "review_actions");

            migrationBuilder.DropTable(
                name: "review_number_sequences");

            migrationBuilder.DropTable(
                name: "incident_reviews");

            migrationBuilder.DropIndex(
                name: "ix_request_tasks_review_id",
                table: "request_tasks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports");

            migrationBuilder.DropColumn(
                name: "review_id",
                table: "request_tasks");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_kind",
                table: "document_exports",
                sql: "kind IN ('Incident', 'ServiceRequest', 'Report', 'AssetLabels', 'ImprovementRegister')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_exports_subject",
                table: "document_exports",
                sql: "(kind IN ('Report', 'AssetLabels', 'ImprovementRegister')) = (entity_id IS NULL AND parameters IS NOT NULL)");
        }
    }
}
