using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <summary>
    /// Task P3 (module 25): experience surveys on survey forms (forms.kind), their invitations and
    /// answers, and experience targets (XLAs), under row-level security; the experience dashboard for
    /// scheduled reports; and the function the survey job uses to find tenants with an active survey.
    /// </summary>
    public partial class SurveysExperienceTargets : Migration
    {
        private static readonly string[] Tables = ["surveys", "survey_invitations", "survey_responses", "experience_targets"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "forms",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Ticket");

            migrationBuilder.CreateTable(
                name: "surveys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    form_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    anonymous = table.Column<bool>(type: "boolean", nullable: false),
                    sample_percent = table.Column<int>(type: "integer", nullable: false),
                    filters = table.Column<string>(type: "jsonb", nullable: false),
                    audience = table.Column<string>(type: "jsonb", nullable: false),
                    frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    interval = table.Column<int>(type: "integer", nullable: false),
                    next_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    checked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expiry_days = table.Column<int>(type: "integer", nullable: false),
                    score_field = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    effort_field = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    follow_up_below = table.Column<int>(type: "integer", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    intro_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    intro_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    name_en = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_surveys", x => x.id);
                    table.CheckConstraint("ck_surveys_expiry", "expiry_days BETWEEN 1 AND 60");
                    table.CheckConstraint("ck_surveys_filters", "jsonb_typeof(filters) = 'object' AND jsonb_typeof(audience) = 'object'");
                    table.CheckConstraint("ck_surveys_follow_up", "follow_up_below IS NULL OR follow_up_below BETWEEN 0 AND 10");
                    table.CheckConstraint("ck_surveys_frequency", "frequency IN ('Once', 'Days', 'Weeks', 'Months')");
                    table.CheckConstraint("ck_surveys_interval", "interval BETWEEN 1 AND 12");
                    table.CheckConstraint("ck_surveys_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
                    table.CheckConstraint("ck_surveys_sample", "sample_percent BETWEEN 1 AND 100");
                    table.CheckConstraint("ck_surveys_trigger", "trigger IN ('AfterResolution', 'Audience')");
                    table.ForeignKey(
                        name: "fk_surveys_forms_form_id",
                        column: x => x.form_id,
                        principalTable: "forms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_surveys_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_surveys_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "experience_targets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metric = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    survey_id = table.Column<Guid>(type: "uuid", nullable: true),
                    record_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    period = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    name_ar = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    name_en = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_experience_targets", x => x.id);
                    table.CheckConstraint("ck_experience_targets_metric", "metric IN ('Happiness', 'SurveyScore', 'Effort', 'ReopenRate', 'FirstContactRate')");
                    table.CheckConstraint("ck_experience_targets_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
                    table.CheckConstraint("ck_experience_targets_period", "period IN ('Month', 'Quarter')");
                    table.CheckConstraint("ck_experience_targets_survey", "(metric IN ('SurveyScore', 'Effort')) = (survey_id IS NOT NULL)");
                    table.CheckConstraint("ck_experience_targets_target", "target >= 0 AND target <= 100");
                    table.ForeignKey(
                        name: "fk_experience_targets_catalog_services_service_id",
                        column: x => x.service_id,
                        principalTable: "catalog_services",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_experience_targets_surveys_survey_id",
                        column: x => x.survey_id,
                        principalTable: "surveys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_experience_targets_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "survey_invitations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    survey_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurrence = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_survey_invitations", x => x.id);
                    table.ForeignKey(
                        name: "fk_survey_invitations_surveys_survey_id",
                        column: x => x.survey_id,
                        principalTable: "surveys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_survey_invitations_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_survey_invitations_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_survey_invitations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "survey_responses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    survey_id = table.Column<Guid>(type: "uuid", nullable: false),
                    form_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invitation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    record_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    answers = table.Column<string>(type: "jsonb", nullable: false),
                    score = table.Column<int>(type: "integer", nullable: true),
                    effort = table.Column<int>(type: "integer", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    follow_up_ticket_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_survey_responses", x => x.id);
                    table.CheckConstraint("ck_survey_responses_answers", "jsonb_typeof(answers) = 'object'");
                    table.CheckConstraint("ck_survey_responses_effort", "effort IS NULL OR effort BETWEEN 1 AND 5");
                    table.CheckConstraint("ck_survey_responses_person", "(user_id IS NULL) = (invitation_id IS NULL)");
                    table.CheckConstraint("ck_survey_responses_score", "score IS NULL OR score BETWEEN 0 AND 10");
                    table.ForeignKey(
                        name: "fk_survey_responses_form_versions_form_version_id",
                        column: x => x.form_version_id,
                        principalTable: "form_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_survey_responses_support_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "support_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_survey_responses_survey_invitations_invitation_id",
                        column: x => x.invitation_id,
                        principalTable: "survey_invitations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_survey_responses_surveys_survey_id",
                        column: x => x.survey_id,
                        principalTable: "surveys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_survey_responses_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_survey_responses_tickets_follow_up_ticket_id",
                        column: x => x.follow_up_ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_survey_responses_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_survey_responses_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement', 'Experience')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_forms_kind",
                table: "forms",
                sql: "kind IN ('Ticket', 'Survey')");

            migrationBuilder.CreateIndex(
                name: "ix_experience_targets_service_id",
                table: "experience_targets",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "ix_experience_targets_survey_id",
                table: "experience_targets",
                column: "survey_id");

            migrationBuilder.CreateIndex(
                name: "ix_experience_targets_tenant_id_active",
                table: "experience_targets",
                columns: new[] { "tenant_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_survey_invitations_survey_id_user_id_occurrence",
                table: "survey_invitations",
                columns: new[] { "survey_id", "user_id", "occurrence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_survey_invitations_tenant_id_user_id_sent_at",
                table: "survey_invitations",
                columns: new[] { "tenant_id", "user_id", "sent_at" });

            migrationBuilder.CreateIndex(
                name: "ix_survey_invitations_ticket_id",
                table: "survey_invitations",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_invitations_user_id",
                table: "survey_invitations",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_follow_up_ticket_id",
                table: "survey_responses",
                column: "follow_up_ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_form_version_id",
                table: "survey_responses",
                column: "form_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_group_id",
                table: "survey_responses",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_invitation_id",
                table: "survey_responses",
                column: "invitation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_survey_id",
                table: "survey_responses",
                column: "survey_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_tenant_id_survey_id_submitted_at",
                table: "survey_responses",
                columns: new[] { "tenant_id", "survey_id", "submitted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_ticket_id",
                table: "survey_responses",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_user_id",
                table: "survey_responses",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_created_by_id",
                table: "surveys",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_form_id",
                table: "surveys",
                column: "form_id");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_tenant_id_active_trigger",
                table: "surveys",
                columns: new[] { "tenant_id", "active", "trigger" });

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The survey job looks only at active tenants with an active survey (ids and slugs only).
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_survey_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND EXISTS (SELECT 1 FROM public.surveys s WHERE s.tenant_id = t.id AND s.active)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_survey_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropTable(
                name: "experience_targets");

            migrationBuilder.DropTable(
                name: "survey_responses");

            migrationBuilder.DropTable(
                name: "survey_invitations");

            migrationBuilder.DropTable(
                name: "surveys");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_forms_kind",
                table: "forms");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "forms");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement')");
        }
    }
}
