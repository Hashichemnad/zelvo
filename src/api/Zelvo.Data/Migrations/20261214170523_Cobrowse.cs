using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class Cobrowse : Migration
    {
        private static readonly string[] Tables = ["cobrowse_sessions", "cobrowse_events"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cobrowse_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requester_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    chat_session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    control = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_sequence = table.Column<long>(type: "bigint", nullable: false),
                    agent_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cobrowse_sessions", x => x.id);
                    table.CheckConstraint("ck_cobrowse_sessions_agent", "state = 'WaitingForAgent' OR state = 'Ended' OR agent_id IS NOT NULL");
                    table.CheckConstraint("ck_cobrowse_sessions_code", "state <> 'WaitingForAgent' OR code_hash IS NOT NULL");
                    table.CheckConstraint("ck_cobrowse_sessions_control", "control IN ('None', 'Requested', 'Granted')");
                    table.CheckConstraint("ck_cobrowse_sessions_control_active", "control = 'None' OR state = 'Active'");
                    table.CheckConstraint("ck_cobrowse_sessions_end_reason", "end_reason IS NULL OR end_reason IN ('Requester', 'Agent', 'Declined', 'Expired', 'Idle', 'LeftPortal')");
                    table.CheckConstraint("ck_cobrowse_sessions_ended", "(state = 'Ended') = (ended_at IS NOT NULL AND end_reason IS NOT NULL)");
                    table.CheckConstraint("ck_cobrowse_sessions_state", "state IN ('WaitingForAgent', 'Requested', 'Active', 'Ended')");
                    table.ForeignKey(
                        name: "fk_cobrowse_sessions_chat_sessions_chat_session_id",
                        column: x => x.chat_session_id,
                        principalTable: "chat_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_cobrowse_sessions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cobrowse_sessions_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_cobrowse_sessions_users_agent_id",
                        column: x => x.agent_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_cobrowse_sessions_users_requester_id",
                        column: x => x.requester_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "cobrowse_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cobrowse_events", x => x.id);
                    table.CheckConstraint("ck_cobrowse_events_direction", "direction IN ('ToAgent', 'ToRequester')");
                    table.CheckConstraint("ck_cobrowse_events_payload", "length(payload) <= 2097152");
                    table.ForeignKey(
                        name: "fk_cobrowse_events_cobrowse_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "cobrowse_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cobrowse_events_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_events_session_id_sequence",
                table: "cobrowse_events",
                columns: new[] { "session_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_events_tenant_id",
                table: "cobrowse_events",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_agent_id",
                table: "cobrowse_sessions",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_chat_session_id",
                table: "cobrowse_sessions",
                column: "chat_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_requester_id",
                table: "cobrowse_sessions",
                column: "requester_id");

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_tenant_id_code_hash",
                table: "cobrowse_sessions",
                columns: new[] { "tenant_id", "code_hash" },
                unique: true,
                filter: "state = 'WaitingForAgent'");

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_tenant_id_state",
                table: "cobrowse_sessions",
                columns: new[] { "tenant_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_cobrowse_sessions_ticket_id",
                table: "cobrowse_sessions",
                column: "ticket_id");

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The co-browse job looks only at tenants with sessions that are not over.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_cobrowse_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.cobrowse_sessions s WHERE s.tenant_id = t.id AND s.state <> 'Ended')
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_cobrowse_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropTable(
                name: "cobrowse_events");

            migrationBuilder.DropTable(
                name: "cobrowse_sessions");
        }
    }
}
