using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class ImprovementDueAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "due_alerted_for",
                table: "improvement_items",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "overdue_alerted_for",
                table: "improvement_items",
                type: "date",
                nullable: true);

            // Task M4: the hourly due and overdue alerts look only at tenants with open items that have a target date.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_improvement_job_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND EXISTS (
                        SELECT 1 FROM public.improvement_items i
                        WHERE i.tenant_id = t.id AND i.target_date IS NOT NULL AND i.status NOT IN ('Done', 'Rejected'))
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_improvement_job_tenants();");

            migrationBuilder.DropColumn(
                name: "due_alerted_for",
                table: "improvement_items");

            migrationBuilder.DropColumn(
                name: "overdue_alerted_for",
                table: "improvement_items");
        }
    }
}
