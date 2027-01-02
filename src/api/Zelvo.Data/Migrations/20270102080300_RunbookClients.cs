using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <summary>
    /// Runs of runbooks, their steps and the AI's suggestions belong to the client of what they are
    /// for (modules 29 and 30).
    /// </summary>
    public partial class RunbookClients : Migration
    {
        // Read again by ClientPartition.HangsOn to erase a client.
        internal static readonly (string Table, (string, string, string)[] Parents)[] Through =
        [
            ("runbook_runs", [("ticket_id", "tickets", "id"), ("alert_group_id", "alert_groups", "id"), ("configuration_item_id", "configuration_items", "id")]),
            ("runbook_run_steps", [("run_id", "runbook_runs", "id")]),
            ("runbook_suggestions", [("ticket_id", "tickets", "id"), ("alert_group_id", "alert_groups", "id")]),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, parents) in Through)
            {
                migrationBuilder.EnableClientThrough(table, parents);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _) in Through)
            {
                migrationBuilder.Sql($"DROP POLICY client_isolation ON \"{table}\";");
            }
        }
    }
}
