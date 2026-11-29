using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class MaintenanceWindows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "suppressed_by_change_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "suppressed_by_window_id",
                table: "monitoring_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "maintenance_windows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    configuration_item_ids = table.Column<string>(type: "jsonb", nullable: false),
                    class_ids = table.Column<string>(type: "jsonb", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    title_ar = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    title_en = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_windows", x => x.id);
                    table.CheckConstraint("ck_maintenance_windows_classes", "jsonb_typeof(class_ids) = 'array'");
                    table.CheckConstraint("ck_maintenance_windows_items", "jsonb_typeof(configuration_item_ids) = 'array'");
                    table.CheckConstraint("ck_maintenance_windows_period", "ends_at > starts_at");
                    table.ForeignKey(
                        name: "fk_maintenance_windows_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_windows_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_suppressed_by_change_id",
                table: "monitoring_alerts",
                column: "suppressed_by_change_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_alerts_suppressed_by_window_id",
                table: "monitoring_alerts",
                column: "suppressed_by_window_id");

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_windows_created_by_id",
                table: "maintenance_windows",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_windows_tenant_id_ends_at",
                table: "maintenance_windows",
                columns: new[] { "tenant_id", "ends_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_maintenance_windows_suppressed_by_window_",
                table: "monitoring_alerts",
                column: "suppressed_by_window_id",
                principalTable: "maintenance_windows",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_alerts_tickets_suppressed_by_change_id",
                table: "monitoring_alerts",
                column: "suppressed_by_change_id",
                principalTable: "tickets",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.EnableTenantIsolation("maintenance_windows");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantIsolation("maintenance_windows");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_maintenance_windows_suppressed_by_window_",
                table: "monitoring_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_alerts_tickets_suppressed_by_change_id",
                table: "monitoring_alerts");

            migrationBuilder.DropTable(
                name: "maintenance_windows");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_suppressed_by_change_id",
                table: "monitoring_alerts");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_alerts_suppressed_by_window_id",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "suppressed_by_change_id",
                table: "monitoring_alerts");

            migrationBuilder.DropColumn(
                name: "suppressed_by_window_id",
                table: "monitoring_alerts");
        }
    }
}
