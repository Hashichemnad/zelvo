using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class EvidenceReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_day_of_month",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_frequency",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_day_of_month",
                table: "report_schedules",
                sql: "(frequency IN ('Monthly', 'Quarterly')) = (day_of_month IS NOT NULL) AND (day_of_month IS NULL OR day_of_month BETWEEN 1 AND 28)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_frequency",
                table: "report_schedules",
                sql: "frequency IN ('Daily', 'Weekly', 'Monthly', 'Quarterly')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement', 'Experience', 'Billing', 'Evidence')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_day_of_month",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_frequency",
                table: "report_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_day_of_month",
                table: "report_schedules",
                sql: "(frequency = 'Monthly') = (day_of_month IS NOT NULL) AND (day_of_month IS NULL OR day_of_month BETWEEN 1 AND 28)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_frequency",
                table: "report_schedules",
                sql: "frequency IN ('Daily', 'Weekly', 'Monthly')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_schedules_report",
                table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement', 'Experience', 'Billing')");
        }
    }
}
