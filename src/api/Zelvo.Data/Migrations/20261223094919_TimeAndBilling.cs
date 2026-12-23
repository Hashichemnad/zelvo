using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class TimeAndBilling : Migration
    {
        // Read again by ClientPartition.HangsOn to export and erase a client.
        internal static readonly (string Table, (string, string, string)[] Parents)[] Through =
        [
            ("time_entries", [("ticket_id", "tickets", "id")]),
            ("time_timers", [("ticket_id", "tickets", "id")]),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "client_contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULL"),
                    from_month = table.Column<DateOnly>(type: "date", nullable: false),
                    hours_per_month = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    overage_note_ar = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    overage_note_en = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_contracts", x => x.id);
                    table.CheckConstraint("ck_client_contracts_hours", "hours_per_month IS NULL OR hours_per_month BETWEEN 0 AND 100000");
                    table.CheckConstraint("ck_client_contracts_month", "extract(day FROM from_month) = 1");
                    table.ForeignKey(
                        name: "fk_client_contracts_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_client_contracts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "time_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    minutes = table.Column<int>(type: "integer", nullable: false),
                    billable = table.Column<bool>(type: "boolean", nullable: false),
                    work_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_time_entries", x => x.id);
                    table.CheckConstraint("ck_time_entries_minutes", "minutes BETWEEN 1 AND 1440");
                    table.ForeignKey(
                        name: "fk_time_entries_request_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "request_tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_time_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_time_entries_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_time_entries_users_person_id",
                        column: x => x.person_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "time_timers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_time_timers", x => x.id);
                    table.ForeignKey(
                        name: "fk_time_timers_request_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "request_tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_time_timers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_time_timers_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_time_timers_users_person_id",
                        column: x => x.person_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_client_contracts_client_id",
                table: "client_contracts",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_contracts_tenant_id_client_id_from_month",
                table: "client_contracts",
                columns: new[] { "tenant_id", "client_id", "from_month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_time_entries_person_id_date",
                table: "time_entries",
                columns: new[] { "person_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_time_entries_task_id",
                table: "time_entries",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_time_entries_tenant_id_date",
                table: "time_entries",
                columns: new[] { "tenant_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_time_entries_ticket_id",
                table: "time_entries",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_time_timers_person_id",
                table: "time_timers",
                column: "person_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_time_timers_task_id",
                table: "time_timers",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_time_timers_tenant_id",
                table: "time_timers",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_time_timers_ticket_id",
                table: "time_timers",
                column: "ticket_id");
        
            foreach (var table in new[] { "time_entries", "time_timers", "client_contracts" })
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // Time belongs to the client of its ticket; a contract to its client.
            foreach (var (table, parents) in Through)
            {
                migrationBuilder.EnableClientThrough(table, parents);
            }

            migrationBuilder.EnableClientShared("client_contracts");

            migrationBuilder.DropCheckConstraint(name: "ck_report_schedules_report", table: "report_schedules");
            migrationBuilder.AddCheckConstraint(name: "ck_report_schedules_report", table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement', 'Experience', 'Billing')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM report_schedules WHERE report = 'Billing';");
            migrationBuilder.DropCheckConstraint(name: "ck_report_schedules_report", table: "report_schedules");
            migrationBuilder.AddCheckConstraint(name: "ck_report_schedules_report", table: "report_schedules",
                sql: "report IN ('Overview', 'Volumes', 'Backlog', 'Sla', 'Agents', 'Happiness', 'Improvement', 'Experience')");

            migrationBuilder.DropTable(
                name: "client_contracts");

            migrationBuilder.DropTable(
                name: "time_entries");

            migrationBuilder.DropTable(
                name: "time_timers");
        }
    }
}
