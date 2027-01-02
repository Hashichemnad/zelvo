using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClientMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id_version",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id1",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_form_bindings_tenant_id_record_type_custom_record_type_id_c",
                table: "form_bindings");

            migrationBuilder.AddColumn<string>(
                name: "client_access",
                table: "webhook_subscriptions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Own");

            migrationBuilder.AddColumn<Guid[]>(
                name: "client_ids",
                table: "webhook_subscriptions",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "voice_themes",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "users",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "tickets",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "tenant_domains",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "survey_responses",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "status_subscribers",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "status_incidents",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "status_components",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "software_licenses",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "sla_policies",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "service_catalogs",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "offered_to",
                table: "service_catalogs",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "report_schedules",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "problem_suggestions",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "privacy_notices",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "monitoring_sources",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "messaging_channels",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "mcp_actions",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "maintenance_windows",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "served_client_id",
                table: "mailboxes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "locations",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "kb_articles",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "offered_to",
                table: "kb_articles",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "improvement_items",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "happiness_ratings",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "form_bindings",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "departments",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "customer_groups",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "connectors",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "configuration_items",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "ci_discovery_sources",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "chat_widgets",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "change_blackouts",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "catalog_services",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "offered_to",
                table: "catalog_services",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "business_calendars",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "asset_contracts",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.AddColumn<string>(
                name: "client_access",
                table: "api_clients",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Own");

            migrationBuilder.AddColumn<Guid[]>(
                name: "client_ids",
                table: "api_clients",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "alert_groups",
                type: "uuid",
                nullable: true,
                defaultValueSql: "NULL");

            migrationBuilder.CreateTable(
                name: "clients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    email_domains = table.Column<List<string>>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clients", x => x.id);
                    table.CheckConstraint("ck_clients_key", "key ~ '^[a-z0-9]([a-z0-9-]{0,38}[a-z0-9])?$'");
                    table.ForeignKey(
                        name: "fk_clients_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "client_access",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_access", x => x.id);
                    table.CheckConstraint("ck_client_access_who", "num_nonnulls(user_id, group_id) = 1");
                    table.ForeignKey(
                        name: "fk_client_access_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_client_access_support_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "support_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_client_access_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_client_access_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_voice_themes_client_id",
                table: "voice_themes",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_client_id",
                table: "users",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_tickets_client_id",
                table: "tickets",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_tenant_domains_client_id",
                table: "tenant_domains",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_survey_responses_client_id",
                table: "survey_responses",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_subscribers_client_id",
                table: "status_subscribers",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_incidents_client_id",
                table: "status_incidents",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_components_client_id",
                table: "status_components",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_software_licenses_client_id",
                table: "software_licenses",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_sla_policies_client_id",
                table: "sla_policies",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_catalogs_client_id",
                table: "service_catalogs",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_report_schedules_client_id",
                table: "report_schedules",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_problem_suggestions_client_id",
                table: "problem_suggestions",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_client_id",
                table: "privacy_notices",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id_client_id",
                table: "privacy_notices",
                columns: new[] { "tenant_id", "client_id" },
                unique: true,
                filter: "state = 'Draft'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id_client_id_version",
                table: "privacy_notices",
                columns: new[] { "tenant_id", "client_id", "version" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id_client_id1",
                table: "privacy_notices",
                columns: new[] { "tenant_id", "client_id" },
                unique: true,
                filter: "state = 'Published'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_sources_client_id",
                table: "monitoring_sources",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_messaging_channels_client_id",
                table: "messaging_channels",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_actions_client_id",
                table: "mcp_actions",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_windows_client_id",
                table: "maintenance_windows",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_mailboxes_served_client_id",
                table: "mailboxes",
                column: "served_client_id");

            migrationBuilder.CreateIndex(
                name: "ix_locations_client_id",
                table: "locations",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_kb_articles_client_id",
                table: "kb_articles",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_improvement_items_client_id",
                table: "improvement_items",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_happiness_ratings_client_id",
                table: "happiness_ratings",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_bindings_client_id",
                table: "form_bindings",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_bindings_tenant_id_client_id_record_type_custom_record",
                table: "form_bindings",
                columns: new[] { "tenant_id", "client_id", "record_type", "custom_record_type_id", "category_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_departments_client_id",
                table: "departments",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_groups_client_id",
                table: "customer_groups",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_connectors_client_id",
                table: "connectors",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_client_id",
                table: "configuration_items",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_ci_discovery_sources_client_id",
                table: "ci_discovery_sources",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_widgets_client_id",
                table: "chat_widgets",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_client_id",
                table: "chat_sessions",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_change_blackouts_client_id",
                table: "change_blackouts",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_catalog_services_client_id",
                table: "catalog_services",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_business_calendars_client_id",
                table: "business_calendars",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_contracts_client_id",
                table: "asset_contracts",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_groups_client_id",
                table: "alert_groups",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_client_id_group_id",
                table: "client_access",
                columns: new[] { "client_id", "group_id" },
                unique: true,
                filter: "group_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_client_id_user_id",
                table: "client_access",
                columns: new[] { "client_id", "user_id" },
                unique: true,
                filter: "user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_group_id",
                table: "client_access",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_tenant_id",
                table: "client_access",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_user_id",
                table: "client_access",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_clients_tenant_id_key",
                table: "clients",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_alert_groups_clients_client_id",
                table: "alert_groups",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_asset_contracts_clients_client_id",
                table: "asset_contracts",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_business_calendars_clients_client_id",
                table: "business_calendars",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_catalog_services_clients_client_id",
                table: "catalog_services",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_change_blackouts_clients_client_id",
                table: "change_blackouts",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_chat_sessions_clients_client_id",
                table: "chat_sessions",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_chat_widgets_clients_client_id",
                table: "chat_widgets",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_ci_discovery_sources_clients_client_id",
                table: "ci_discovery_sources",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_configuration_items_clients_client_id",
                table: "configuration_items",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_connectors_clients_client_id",
                table: "connectors",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_groups_clients_client_id",
                table: "customer_groups",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_departments_clients_client_id",
                table: "departments",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_form_bindings_clients_client_id",
                table: "form_bindings",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_happiness_ratings_clients_client_id",
                table: "happiness_ratings",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_improvement_items_clients_client_id",
                table: "improvement_items",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_kb_articles_clients_client_id",
                table: "kb_articles",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_locations_clients_client_id",
                table: "locations",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mailboxes_clients_served_client_id",
                table: "mailboxes",
                column: "served_client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_maintenance_windows_clients_client_id",
                table: "maintenance_windows",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mcp_actions_clients_client_id",
                table: "mcp_actions",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_messaging_channels_clients_client_id",
                table: "messaging_channels",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_monitoring_sources_clients_client_id",
                table: "monitoring_sources",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_privacy_notices_clients_client_id",
                table: "privacy_notices",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_problem_suggestions_clients_client_id",
                table: "problem_suggestions",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_report_schedules_clients_client_id",
                table: "report_schedules",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_service_catalogs_clients_client_id",
                table: "service_catalogs",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sla_policies_clients_client_id",
                table: "sla_policies",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_software_licenses_clients_client_id",
                table: "software_licenses",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_status_components_clients_client_id",
                table: "status_components",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_status_incidents_clients_client_id",
                table: "status_incidents",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_status_subscribers_clients_client_id",
                table: "status_subscribers",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_survey_responses_clients_client_id",
                table: "survey_responses",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_tenant_domains_clients_client_id",
                table: "tenant_domains",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_tickets_clients_client_id",
                table: "tickets",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_users_clients_client_id",
                table: "users",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_voice_themes_clients_client_id",
                table: "voice_themes",
                column: "client_id",
                principalTable: "clients",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            AddClientIsolation(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RemoveClientIsolation(migrationBuilder);

            migrationBuilder.DropForeignKey(
                name: "fk_alert_groups_clients_client_id",
                table: "alert_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_asset_contracts_clients_client_id",
                table: "asset_contracts");

            migrationBuilder.DropForeignKey(
                name: "fk_business_calendars_clients_client_id",
                table: "business_calendars");

            migrationBuilder.DropForeignKey(
                name: "fk_catalog_services_clients_client_id",
                table: "catalog_services");

            migrationBuilder.DropForeignKey(
                name: "fk_change_blackouts_clients_client_id",
                table: "change_blackouts");

            migrationBuilder.DropForeignKey(
                name: "fk_chat_sessions_clients_client_id",
                table: "chat_sessions");

            migrationBuilder.DropForeignKey(
                name: "fk_chat_widgets_clients_client_id",
                table: "chat_widgets");

            migrationBuilder.DropForeignKey(
                name: "fk_ci_discovery_sources_clients_client_id",
                table: "ci_discovery_sources");

            migrationBuilder.DropForeignKey(
                name: "fk_configuration_items_clients_client_id",
                table: "configuration_items");

            migrationBuilder.DropForeignKey(
                name: "fk_connectors_clients_client_id",
                table: "connectors");

            migrationBuilder.DropForeignKey(
                name: "fk_customer_groups_clients_client_id",
                table: "customer_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_departments_clients_client_id",
                table: "departments");

            migrationBuilder.DropForeignKey(
                name: "fk_form_bindings_clients_client_id",
                table: "form_bindings");

            migrationBuilder.DropForeignKey(
                name: "fk_happiness_ratings_clients_client_id",
                table: "happiness_ratings");

            migrationBuilder.DropForeignKey(
                name: "fk_improvement_items_clients_client_id",
                table: "improvement_items");

            migrationBuilder.DropForeignKey(
                name: "fk_kb_articles_clients_client_id",
                table: "kb_articles");

            migrationBuilder.DropForeignKey(
                name: "fk_locations_clients_client_id",
                table: "locations");

            migrationBuilder.DropForeignKey(
                name: "fk_mailboxes_clients_served_client_id",
                table: "mailboxes");

            migrationBuilder.DropForeignKey(
                name: "fk_maintenance_windows_clients_client_id",
                table: "maintenance_windows");

            migrationBuilder.DropForeignKey(
                name: "fk_mcp_actions_clients_client_id",
                table: "mcp_actions");

            migrationBuilder.DropForeignKey(
                name: "fk_messaging_channels_clients_client_id",
                table: "messaging_channels");

            migrationBuilder.DropForeignKey(
                name: "fk_monitoring_sources_clients_client_id",
                table: "monitoring_sources");

            migrationBuilder.DropForeignKey(
                name: "fk_privacy_notices_clients_client_id",
                table: "privacy_notices");

            migrationBuilder.DropForeignKey(
                name: "fk_problem_suggestions_clients_client_id",
                table: "problem_suggestions");

            migrationBuilder.DropForeignKey(
                name: "fk_report_schedules_clients_client_id",
                table: "report_schedules");

            migrationBuilder.DropForeignKey(
                name: "fk_service_catalogs_clients_client_id",
                table: "service_catalogs");

            migrationBuilder.DropForeignKey(
                name: "fk_sla_policies_clients_client_id",
                table: "sla_policies");

            migrationBuilder.DropForeignKey(
                name: "fk_software_licenses_clients_client_id",
                table: "software_licenses");

            migrationBuilder.DropForeignKey(
                name: "fk_status_components_clients_client_id",
                table: "status_components");

            migrationBuilder.DropForeignKey(
                name: "fk_status_incidents_clients_client_id",
                table: "status_incidents");

            migrationBuilder.DropForeignKey(
                name: "fk_status_subscribers_clients_client_id",
                table: "status_subscribers");

            migrationBuilder.DropForeignKey(
                name: "fk_survey_responses_clients_client_id",
                table: "survey_responses");

            migrationBuilder.DropForeignKey(
                name: "fk_tenant_domains_clients_client_id",
                table: "tenant_domains");

            migrationBuilder.DropForeignKey(
                name: "fk_tickets_clients_client_id",
                table: "tickets");

            migrationBuilder.DropForeignKey(
                name: "fk_users_clients_client_id",
                table: "users");

            migrationBuilder.DropForeignKey(
                name: "fk_voice_themes_clients_client_id",
                table: "voice_themes");

            migrationBuilder.DropTable(
                name: "client_access");

            migrationBuilder.DropTable(
                name: "clients");

            migrationBuilder.DropIndex(
                name: "ix_voice_themes_client_id",
                table: "voice_themes");

            migrationBuilder.DropIndex(
                name: "ix_users_client_id",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_tickets_client_id",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_tenant_domains_client_id",
                table: "tenant_domains");

            migrationBuilder.DropIndex(
                name: "ix_survey_responses_client_id",
                table: "survey_responses");

            migrationBuilder.DropIndex(
                name: "ix_status_subscribers_client_id",
                table: "status_subscribers");

            migrationBuilder.DropIndex(
                name: "ix_status_incidents_client_id",
                table: "status_incidents");

            migrationBuilder.DropIndex(
                name: "ix_status_components_client_id",
                table: "status_components");

            migrationBuilder.DropIndex(
                name: "ix_software_licenses_client_id",
                table: "software_licenses");

            migrationBuilder.DropIndex(
                name: "ix_sla_policies_client_id",
                table: "sla_policies");

            migrationBuilder.DropIndex(
                name: "ix_service_catalogs_client_id",
                table: "service_catalogs");

            migrationBuilder.DropIndex(
                name: "ix_report_schedules_client_id",
                table: "report_schedules");

            migrationBuilder.DropIndex(
                name: "ix_problem_suggestions_client_id",
                table: "problem_suggestions");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_client_id",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id_client_id",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id_client_id_version",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_privacy_notices_tenant_id_client_id1",
                table: "privacy_notices");

            migrationBuilder.DropIndex(
                name: "ix_monitoring_sources_client_id",
                table: "monitoring_sources");

            migrationBuilder.DropIndex(
                name: "ix_messaging_channels_client_id",
                table: "messaging_channels");

            migrationBuilder.DropIndex(
                name: "ix_mcp_actions_client_id",
                table: "mcp_actions");

            migrationBuilder.DropIndex(
                name: "ix_maintenance_windows_client_id",
                table: "maintenance_windows");

            migrationBuilder.DropIndex(
                name: "ix_mailboxes_served_client_id",
                table: "mailboxes");

            migrationBuilder.DropIndex(
                name: "ix_locations_client_id",
                table: "locations");

            migrationBuilder.DropIndex(
                name: "ix_kb_articles_client_id",
                table: "kb_articles");

            migrationBuilder.DropIndex(
                name: "ix_improvement_items_client_id",
                table: "improvement_items");

            migrationBuilder.DropIndex(
                name: "ix_happiness_ratings_client_id",
                table: "happiness_ratings");

            migrationBuilder.DropIndex(
                name: "ix_form_bindings_client_id",
                table: "form_bindings");

            migrationBuilder.DropIndex(
                name: "ix_form_bindings_tenant_id_client_id_record_type_custom_record",
                table: "form_bindings");

            migrationBuilder.DropIndex(
                name: "ix_departments_client_id",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "ix_customer_groups_client_id",
                table: "customer_groups");

            migrationBuilder.DropIndex(
                name: "ix_connectors_client_id",
                table: "connectors");

            migrationBuilder.DropIndex(
                name: "ix_configuration_items_client_id",
                table: "configuration_items");

            migrationBuilder.DropIndex(
                name: "ix_ci_discovery_sources_client_id",
                table: "ci_discovery_sources");

            migrationBuilder.DropIndex(
                name: "ix_chat_widgets_client_id",
                table: "chat_widgets");

            migrationBuilder.DropIndex(
                name: "ix_chat_sessions_client_id",
                table: "chat_sessions");

            migrationBuilder.DropIndex(
                name: "ix_change_blackouts_client_id",
                table: "change_blackouts");

            migrationBuilder.DropIndex(
                name: "ix_catalog_services_client_id",
                table: "catalog_services");

            migrationBuilder.DropIndex(
                name: "ix_business_calendars_client_id",
                table: "business_calendars");

            migrationBuilder.DropIndex(
                name: "ix_asset_contracts_client_id",
                table: "asset_contracts");

            migrationBuilder.DropIndex(
                name: "ix_alert_groups_client_id",
                table: "alert_groups");

            migrationBuilder.DropColumn(
                name: "client_access",
                table: "webhook_subscriptions");

            migrationBuilder.DropColumn(
                name: "client_ids",
                table: "webhook_subscriptions");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "voice_themes");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "users");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "tenant_domains");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "survey_responses");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "status_subscribers");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "status_incidents");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "status_components");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "software_licenses");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "sla_policies");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "service_catalogs");

            migrationBuilder.DropColumn(
                name: "offered_to",
                table: "service_catalogs");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "report_schedules");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "problem_suggestions");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "privacy_notices");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "monitoring_sources");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "messaging_channels");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "mcp_actions");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "maintenance_windows");

            migrationBuilder.DropColumn(
                name: "served_client_id",
                table: "mailboxes");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "locations");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "offered_to",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "improvement_items");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "happiness_ratings");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "form_bindings");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "departments");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "customer_groups");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "connectors");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "configuration_items");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "ci_discovery_sources");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "chat_widgets");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "change_blackouts");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "offered_to",
                table: "catalog_services");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "business_calendars");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "asset_contracts");

            migrationBuilder.DropColumn(
                name: "client_access",
                table: "api_clients");

            migrationBuilder.DropColumn(
                name: "client_ids",
                table: "api_clients");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "alert_groups");

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id",
                table: "privacy_notices",
                column: "tenant_id",
                unique: true,
                filter: "state = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id_version",
                table: "privacy_notices",
                columns: new[] { "tenant_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_privacy_notices_tenant_id1",
                table: "privacy_notices",
                column: "tenant_id",
                unique: true,
                filter: "state = 'Published'");

            migrationBuilder.CreateIndex(
                name: "ix_form_bindings_tenant_id_record_type_custom_record_type_id_c",
                table: "form_bindings",
                columns: new[] { "tenant_id", "record_type", "custom_record_type_id", "category_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }
    }
}
