using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClientExperience : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "client_brandings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULL"),
                    draft = table.Column<string>(type: "jsonb", nullable: false),
                    published = table.Column<string>(type: "jsonb", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_brandings", x => x.id);
                    table.ForeignKey(
                        name: "fk_client_brandings_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_client_brandings_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_client_brandings_users_published_by_id",
                        column: x => x.published_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "client_notification_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULL"),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    action_ar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    action_en = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    body_ar = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    body_en = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    in_app_ar = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    in_app_en = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    subject_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    subject_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_notification_templates", x => x.id);
                    table.ForeignKey(
                        name: "fk_client_notification_templates_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_client_notification_templates_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_client_brandings_client_id",
                table: "client_brandings",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_brandings_published_by_id",
                table: "client_brandings",
                column: "published_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_brandings_tenant_id_client_id",
                table: "client_brandings",
                columns: new[] { "tenant_id", "client_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_notification_templates_client_id",
                table: "client_notification_templates",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_notification_templates_tenant_id_client_id_event_type",
                table: "client_notification_templates",
                columns: new[] { "tenant_id", "client_id", "event_type" },
                unique: true);

            foreach (var table in new[] { "client_brandings", "client_notification_templates" })
            {
                migrationBuilder.EnableTenantIsolation(table);
                migrationBuilder.EnableClientShared(table);
            }

            // Task T2: a verified host may belong to one client of the tenant (its portal).
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_client_for_host(p_host text)
                RETURNS uuid
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT d.client_id
                    FROM public.tenant_domains d
                    JOIN public.tenants t ON t.id = d.tenant_id
                    WHERE d.host = lower(p_host) AND d.status = 'Verified' AND t.status = 'Active'
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_client_for_host(text);");

            migrationBuilder.DropTable(
                name: "client_brandings");

            migrationBuilder.DropTable(
                name: "client_notification_templates");
        }
    }
}
