using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScreenRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "recording_seconds",
                table: "ticket_attachments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ticket_attachments_recording_seconds",
                table: "ticket_attachments",
                sql: "recording_seconds IS NULL OR recording_seconds > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ticket_attachments_recording_seconds",
                table: "ticket_attachments");

            migrationBuilder.DropColumn(
                name: "recording_seconds",
                table: "ticket_attachments");
        }
    }
}
