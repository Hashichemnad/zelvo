using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class VirtualAgentActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "api_client_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "chat_session_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "on_behalf_of_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "virtual_agent_action_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "virtual_agent_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tool = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    agent_client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    mcp_server_id = table.Column<Guid>(type: "uuid", nullable: true),
                    connector_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operation = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    script_id = table.Column<Guid>(type: "uuid", nullable: true),
                    inputs = table.Column<string>(type: "jsonb", nullable: false),
                    role_keys = table.Column<string[]>(type: "text[]", nullable: false),
                    customer_group_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    signed_in_only = table.Column<bool>(type: "boolean", nullable: false),
                    sensitive = table.Column<bool>(type: "boolean", nullable: false),
                    approval = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    description_en = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    name_en = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_virtual_agent_actions", x => x.id);
                    table.CheckConstraint("ck_virtual_agent_actions_approval", "approval IN ('None', 'PersonConfirms', 'StaffApproves')");
                    table.CheckConstraint("ck_virtual_agent_actions_key", "key ~ '^[a-z][a-z0-9_]{1,39}$'");
                    table.CheckConstraint("ck_virtual_agent_actions_kind", "kind IN ('ZelvoTool', 'McpTool', 'Connector', 'Script')");
                    table.ForeignKey(
                        name: "fk_virtual_agent_actions_api_clients_agent_client_id",
                        column: x => x.agent_client_id,
                        principalTable: "api_clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_virtual_agent_actions_connectors_connector_id",
                        column: x => x.connector_id,
                        principalTable: "connectors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_virtual_agent_actions_mcp_servers_mcp_server_id",
                        column: x => x.mcp_server_id,
                        principalTable: "mcp_servers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_virtual_agent_actions_scripts_script_id",
                        column: x => x.script_id,
                        principalTable: "scripts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_virtual_agent_actions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_chat_session_id",
                table: "mcp_actions",
                column: "chat_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_on_behalf_of_id",
                table: "mcp_actions",
                column: "on_behalf_of_id");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_virtual_agent_action_id_requested_at",
                table: "mcp_actions",
                columns: new[] { "virtual_agent_action_id", "requested_at" },
                filter: "virtual_agent_action_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_virtual_agent_actions_agent_client_id",
                table: "virtual_agent_actions",
                column: "agent_client_id");

            migrationBuilder.CreateIndex(
                name: "ix_virtual_agent_actions_connector_id",
                table: "virtual_agent_actions",
                column: "connector_id");

            migrationBuilder.CreateIndex(
                name: "ix_virtual_agent_actions_mcp_server_id",
                table: "virtual_agent_actions",
                column: "mcp_server_id");

            migrationBuilder.CreateIndex(
                name: "ix_virtual_agent_actions_script_id",
                table: "virtual_agent_actions",
                column: "script_id");

            migrationBuilder.CreateIndex(
                name: "ix_virtual_agent_actions_tenant_id_key",
                table: "virtual_agent_actions",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_chat_sessions_chat_session_id",
                table: "mcp_actions",
                column: "chat_session_id",
                principalTable: "chat_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_users_on_behalf_of_id",
                table: "mcp_actions",
                column: "on_behalf_of_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_virtual_agent_actions_virtual_agent_action_id",
                table: "mcp_actions",
                column: "virtual_agent_action_id",
                principalTable: "virtual_agent_actions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.EnableTenantIsolation("virtual_agent_actions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantIsolation("virtual_agent_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_chat_sessions_chat_session_id",
                table: "mcp_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_users_on_behalf_of_id",
                table: "mcp_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_virtual_agent_actions_virtual_agent_action_id",
                table: "mcp_actions");

            migrationBuilder.DropTable(
                name: "virtual_agent_actions");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_chat_session_id",
                table: "mcp_actions");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_on_behalf_of_id",
                table: "mcp_actions");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_virtual_agent_action_id_requested_at",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "chat_session_id",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "on_behalf_of_id",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "virtual_agent_action_id",
                table: "mcp_actions");

            migrationBuilder.AlterColumn<Guid>(
                name: "api_client_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
