using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Zelvo.Data.Migrations
{
    /// <inheritdoc />
    public partial class VirtualAgentChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ticket_attachments_owner",
                table: "ticket_attachments");

            migrationBuilder.AddColumn<Guid>(
                name: "chat_session_id",
                table: "ticket_attachments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "virtual_agent",
                table: "messaging_channels",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<Guid>(
                name: "widget_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "group_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "answer_due_at",
                table: "chat_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "channel",
                table: "chat_sessions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Web");

            migrationBuilder.AddColumn<string>(
                name: "collected",
                table: "chat_sessions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "lease_until",
                table: "chat_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "messaging_channel_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "messaging_contact_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "attachment_id",
                table: "chat_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid[]>(
                name: "service_citations",
                table: "chat_messages",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_ticket_attachments_chat_session_id",
                table: "ticket_attachments",
                column: "chat_session_id",
                filter: "chat_session_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ticket_attachments_owner",
                table: "ticket_attachments",
                sql: "num_nonnulls(ticket_id, article_id, service_id, branding_slot) = 1 OR (ticket_id IS NULL AND article_id IS NULL AND service_id IS NULL AND branding_slot IS NULL AND (form_field_key IS NOT NULL OR chat_session_id IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_answer_due_at",
                table: "chat_sessions",
                column: "answer_due_at",
                filter: "answer_due_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_messaging_channel_id",
                table: "chat_sessions",
                column: "messaging_channel_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_messaging_contact_id",
                table: "chat_sessions",
                column: "messaging_contact_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_tenant_id_messaging_contact_id_state",
                table: "chat_sessions",
                columns: new[] { "tenant_id", "messaging_contact_id", "state" },
                filter: "messaging_contact_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chat_sessions_channel",
                table: "chat_sessions",
                sql: "channel IN ('Web', 'WhatsApp', 'Sms', 'Teams')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chat_sessions_group",
                table: "chat_sessions",
                sql: "channel <> 'Web' OR group_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chat_sessions_origin",
                table: "chat_sessions",
                sql: "(channel = 'Web') = (widget_id IS NOT NULL) AND (channel = 'Web') = (messaging_channel_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_attachment_id",
                table: "chat_messages",
                column: "attachment_id");

            migrationBuilder.AddForeignKey(
                name: "fk_chat_messages_ticket_attachments_attachment_id",
                table: "chat_messages",
                column: "attachment_id",
                principalTable: "ticket_attachments",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_chat_sessions_messaging_channels_messaging_channel_id",
                table: "chat_sessions",
                column: "messaging_channel_id",
                principalTable: "messaging_channels",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_chat_sessions_messaging_contacts_messaging_contact_id",
                table: "chat_sessions",
                column: "messaging_contact_id",
                principalTable: "messaging_contacts",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_ticket_attachments_chat_sessions_chat_session_id",
                table: "ticket_attachments",
                column: "chat_session_id",
                principalTable: "chat_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Task V1: the API's virtual agent job answers WhatsApp, SMS and Teams conversations in
            // the tenants that have one waiting (ids and slugs only).
            migrationBuilder.Sql("""
                CREATE FUNCTION zelvo_virtual_agent_due_tenants()
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.chat_sessions c WHERE c.tenant_id = t.id AND c.answer_due_at IS NOT NULL AND c.state = 'Assistant')
                $$;
                """);

            // Files sent in a chat belong to the chat: they are not form uploads, never removed after a day.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION zelvo_tenants_with_stale_form_uploads(before timestamptz)
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.ticket_attachments a
                                  WHERE a.tenant_id = t.id AND a.ticket_id IS NULL AND a.article_id IS NULL AND a.service_id IS NULL
                                    AND a.branding_slot IS NULL AND a.chat_session_id IS NULL AND a.uploaded_at < before)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION zelvo_virtual_agent_due_tenants();
                CREATE OR REPLACE FUNCTION zelvo_tenants_with_stale_form_uploads(before timestamptz)
                RETURNS TABLE (id uuid, slug text)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $$
                    SELECT t.id, t.slug::text
                    FROM public.tenants t
                    WHERE t.status = 'Active'
                      AND EXISTS (SELECT 1 FROM public.ticket_attachments a
                                  WHERE a.tenant_id = t.id AND a.ticket_id IS NULL AND a.article_id IS NULL AND a.service_id IS NULL
                                    AND a.branding_slot IS NULL AND a.uploaded_at < before)
                $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_chat_messages_ticket_attachments_attachment_id",
                table: "chat_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_chat_sessions_messaging_channels_messaging_channel_id",
                table: "chat_sessions");

            migrationBuilder.DropForeignKey(
                name: "fk_chat_sessions_messaging_contacts_messaging_contact_id",
                table: "chat_sessions");

            migrationBuilder.DropForeignKey(
                name: "fk_ticket_attachments_chat_sessions_chat_session_id",
                table: "ticket_attachments");

            migrationBuilder.DropIndex(
                name: "ix_ticket_attachments_chat_session_id",
                table: "ticket_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ticket_attachments_owner",
                table: "ticket_attachments");

            migrationBuilder.DropIndex(
                name: "ix_chat_sessions_answer_due_at",
                table: "chat_sessions");

            migrationBuilder.DropIndex(
                name: "ix_chat_sessions_messaging_channel_id",
                table: "chat_sessions");

            migrationBuilder.DropIndex(
                name: "ix_chat_sessions_messaging_contact_id",
                table: "chat_sessions");

            migrationBuilder.DropIndex(
                name: "ix_chat_sessions_tenant_id_messaging_contact_id_state",
                table: "chat_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_chat_sessions_channel",
                table: "chat_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_chat_sessions_group",
                table: "chat_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_chat_sessions_origin",
                table: "chat_sessions");

            migrationBuilder.DropIndex(
                name: "ix_chat_messages_attachment_id",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "chat_session_id",
                table: "ticket_attachments");

            migrationBuilder.DropColumn(
                name: "virtual_agent",
                table: "messaging_channels");

            migrationBuilder.DropColumn(
                name: "answer_due_at",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "channel",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "collected",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "lease_until",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "messaging_channel_id",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "messaging_contact_id",
                table: "chat_sessions");

            migrationBuilder.DropColumn(
                name: "attachment_id",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "service_citations",
                table: "chat_messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "widget_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "group_id",
                table: "chat_sessions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ticket_attachments_owner",
                table: "ticket_attachments",
                sql: "num_nonnulls(ticket_id, article_id, service_id, branding_slot) = 1 OR (ticket_id IS NULL AND article_id IS NULL AND service_id IS NULL AND branding_slot IS NULL AND form_field_key IS NOT NULL)");
        }
    }
}
