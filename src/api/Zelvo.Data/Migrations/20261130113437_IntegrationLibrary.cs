using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class IntegrationLibrary : Migration
    {
        private static readonly string[] Tables = ["library_packages", "library_installs", "library_items"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_script_versions_source",
                table: "script_versions");

            migrationBuilder.AddColumn<int>(
                name: "lookup_cache_minutes",
                table: "data_lists",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "lookup_connector_id",
                table: "data_lists",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_error",
                table: "data_lists",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_items_path",
                table: "data_lists",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_label_ar_path",
                table: "data_lists",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_label_path",
                table: "data_lists",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_operation",
                table: "data_lists",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "lookup_refreshed_at",
                table: "data_lists",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_value_path",
                table: "data_lists",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "library_items",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    package_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    item_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_items", x => new { x.tenant_id, x.package_key, x.kind, x.item_key });
                    table.CheckConstraint("ck_library_items_kind", "kind IN ('Connector', 'MonitoringSource', 'Lookup', 'Script', 'CrmMapping')");
                    table.ForeignKey(
                        name: "fk_library_items_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "library_packages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    publisher = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    signed_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    declaration = table.Column<string>(type: "jsonb", nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    imported_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    choices = table.Column<string>(type: "jsonb", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    description_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    description_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_packages", x => x.id);
                    table.CheckConstraint("ck_library_packages_choices", "jsonb_typeof(choices) = 'object'");
                    table.CheckConstraint("ck_library_packages_content", "jsonb_typeof(content) = 'object'");
                    table.CheckConstraint("ck_library_packages_declaration", "jsonb_typeof(declaration) = 'object'");
                    table.CheckConstraint("ck_library_packages_key", "key ~ '^[a-z][a-z0-9-]{1,39}$'");
                    table.CheckConstraint("ck_library_packages_status", "status IN ('Pending', 'Installed', 'Superseded', 'Discarded', 'Removed')");
                    table.ForeignKey(
                        name: "fk_library_packages_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_packages_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_library_packages_users_imported_by_id",
                        column: x => x.imported_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "library_installs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    package_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    secrets_set = table.Column<List<string>>(type: "text[]", nullable: false),
                    configured_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    configured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_installs", x => x.id);
                    table.CheckConstraint("ck_library_installs_settings", "jsonb_typeof(settings) = 'object'");
                    table.CheckConstraint("ck_library_installs_status", "status IN ('NeedsConfiguration', 'Active', 'Removed')");
                    table.ForeignKey(
                        name: "fk_library_installs_library_packages_package_id",
                        column: x => x.package_id,
                        principalTable: "library_packages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_installs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_installs_users_configured_by_id",
                        column: x => x.configured_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_script_versions_source",
                table: "script_versions",
                sql: "source IN ('Manual', 'AppPackage', 'ConnectorPackage')");

            migrationBuilder.CreateIndex(
                name: "ix_data_lists_lookup_connector_id",
                table: "data_lists",
                column: "lookup_connector_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_installs_configured_by_id",
                table: "library_installs",
                column: "configured_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_installs_package_id",
                table: "library_installs",
                column: "package_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_installs_tenant_id_key",
                table: "library_installs",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_library_items_entity_id",
                table: "library_items",
                column: "entity_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_packages_decided_by_id",
                table: "library_packages",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_packages_imported_by_id",
                table: "library_packages",
                column: "imported_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_packages_tenant_id_key_status",
                table: "library_packages",
                columns: new[] { "tenant_id", "key", "status" });

            migrationBuilder.AddForeignKey(
                name: "fk_data_lists_connectors_lookup_connector_id",
                table: "data_lists",
                column: "lookup_connector_id",
                principalTable: "connectors",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // Task X3: the lookup job looks at active tenants with data lists filled from a connector.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_library_lookup_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active' AND EXISTS (
                        SELECT 1 FROM public.data_lists l WHERE l.tenant_id = t.id AND l.lookup_connector_id IS NOT NULL)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_library_lookup_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropForeignKey(
                name: "fk_data_lists_connectors_lookup_connector_id",
                table: "data_lists");

            migrationBuilder.DropTable(
                name: "library_installs");

            migrationBuilder.DropTable(
                name: "library_items");

            migrationBuilder.DropTable(
                name: "library_packages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_script_versions_source",
                table: "script_versions");

            migrationBuilder.DropIndex(
                name: "ix_data_lists_lookup_connector_id",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_cache_minutes",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_connector_id",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_error",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_items_path",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_label_ar_path",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_label_path",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_operation",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_refreshed_at",
                table: "data_lists");

            migrationBuilder.DropColumn(
                name: "lookup_value_path",
                table: "data_lists");

            migrationBuilder.AddCheckConstraint(
                name: "ck_script_versions_source",
                table: "script_versions",
                sql: "source IN ('Manual', 'AppPackage')");
        }
    }
}
