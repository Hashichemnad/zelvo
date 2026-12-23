using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class RunbookPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_library_items_kind",
                table: "library_items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_items_kind",
                table: "library_items",
                sql: "kind IN ('Connector', 'MonitoringSource', 'Lookup', 'Script', 'Runbook', 'CrmMapping')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_library_items_kind",
                table: "library_items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_items_kind",
                table: "library_items",
                sql: "kind IN ('Connector', 'MonitoringSource', 'Lookup', 'Script', 'CrmMapping')");
        }
    }
}
