using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class StatusSubscriptions : Migration
    {
        private static readonly string[] Tables = ["status_subscribers", "status_deliveries", "status_snapshots"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_consent_records_channel",
                table: "consent_records");

            migrationBuilder.CreateTable(
                name: "status_snapshots",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_snapshots", x => x.tenant_id);
                    table.ForeignKey(
                        name: "fk_status_snapshots_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "status_subscribers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    address = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    component_ids = table.Column<string>(type: "jsonb", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmation_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    confirmation_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmation_attempts = table.Column<int>(type: "integer", nullable: false),
                    unsubscribe_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    privacy_notice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_subscribers", x => x.id);
                    table.CheckConstraint("ck_status_subscribers_channel", "channel IN ('Email', 'Sms', 'WhatsApp')");
                    table.CheckConstraint("ck_status_subscribers_components", "jsonb_typeof(component_ids) = 'array'");
                    table.CheckConstraint("ck_status_subscribers_language", "language IN ('en', 'ar')");
                    table.CheckConstraint("ck_status_subscribers_state", "state IN ('Pending', 'Active')");
                    table.ForeignKey(
                        name: "fk_status_subscribers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_status_subscribers_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "status_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscriber_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    update_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    channel_message_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_deliveries", x => x.id);
                    table.CheckConstraint("ck_status_deliveries_kind", "kind IN ('Confirmation', 'Update')");
                    table.CheckConstraint("ck_status_deliveries_status", "status IN ('Pending', 'Sent', 'Failed', 'Skipped')");
                    table.ForeignKey(
                        name: "fk_status_deliveries_status_incident_updates_update_id",
                        column: x => x.update_id,
                        principalTable: "status_incident_updates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_status_deliveries_status_subscribers_subscriber_id",
                        column: x => x.subscriber_id,
                        principalTable: "status_subscribers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_status_deliveries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_consent_records_channel",
                table: "consent_records",
                sql: "channel IN ('Web', 'Chat', 'Anonymous', 'Staff', 'Api', 'StatusSubscription')");

            migrationBuilder.CreateIndex(
                name: "ix_status_deliveries_subscriber_id_update_id",
                table: "status_deliveries",
                columns: new[] { "subscriber_id", "update_id" });

            migrationBuilder.CreateIndex(
                name: "ix_status_deliveries_tenant_id_status_next_attempt_at",
                table: "status_deliveries",
                columns: new[] { "tenant_id", "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_status_deliveries_update_id",
                table: "status_deliveries",
                column: "update_id");

            migrationBuilder.CreateIndex(
                name: "ix_status_subscribers_confirmation_hash",
                table: "status_subscribers",
                column: "confirmation_hash");

            migrationBuilder.CreateIndex(
                name: "ix_status_subscribers_tenant_id_channel_address",
                table: "status_subscribers",
                columns: new[] { "tenant_id", "channel", "address" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_status_subscribers_unsubscribe_token",
                table: "status_subscribers",
                column: "unsubscribe_token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_status_subscribers_user_id",
                table: "status_subscribers",
                column: "user_id");

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantIsolation(table);
            }

            // The worker's status delivery job looks only at tenants with messages due to subscribers.
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_status_delivery_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.status_deliveries d WHERE d.tenant_id = t.id)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION zelvo_status_delivery_tenants();");
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantIsolation(table);
            }

            migrationBuilder.DropTable(
                name: "status_deliveries");

            migrationBuilder.DropTable(
                name: "status_snapshots");

            migrationBuilder.DropTable(
                name: "status_subscribers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consent_records_channel",
                table: "consent_records");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consent_records_channel",
                table: "consent_records",
                sql: "channel IN ('Web', 'Chat', 'Anonymous', 'Staff', 'Api')");
        }
    }
}
