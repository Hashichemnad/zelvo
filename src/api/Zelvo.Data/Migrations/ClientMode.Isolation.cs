using Microsoft.EntityFrameworkCore.Migrations;

namespace Zelvo.Data.Migrations;

/// <summary>The second partition of task T1: functions, triggers and policies.</summary>
public partial class ClientMode
{
    private static readonly string[] Shared =
    [
        "messaging_channels", "departments", "locations", "customer_groups", "business_calendars",
        "form_bindings", "privacy_notices", "tenant_domains", "chat_widgets",
    ];

    private static readonly (string Table, (string, string)[] FillFrom)[] Records =
    [
        ("tickets", [("requester_id", "users"), ("parent_id", "tickets"), ("follow_up_of_id", "tickets")]),
        ("configuration_items", []),
        ("chat_sessions", [("visitor_user_id", "users"), ("widget_id", "chat_widgets"), ("messaging_channel_id", "messaging_channels")]),
        ("alert_groups", [("root_configuration_item_id", "configuration_items"), ("ticket_id", "tickets")]),
        ("monitoring_sources", []),
        ("ci_discovery_sources", []),
        ("connectors", []),
        ("asset_contracts", []),
        ("software_licenses", []),
        ("maintenance_windows", []),
        ("change_blackouts", [("configuration_item_id", "configuration_items")]),
        ("status_components", [("configuration_item_id", "configuration_items")]),
        ("status_incidents", [("ticket_id", "tickets")]),
        ("status_subscribers", [("user_id", "users")]),
        ("improvement_items", [("theme_id", "voice_themes")]),
        ("voice_themes", []),
        ("problem_suggestions", [("configuration_item_id", "configuration_items")]),
        ("survey_responses", [("user_id", "users"), ("ticket_id", "tickets")]),
        ("happiness_ratings", [("ticket_id", "tickets"), ("user_id", "users")]),
        ("mcp_actions", [("ticket_id", "tickets"), ("on_behalf_of_id", "users")]),
        ("report_schedules", []),
    ];

    // Read again by ClientPartition.HangsOn (task T2) to export and erase a client.
    internal static readonly (string Table, (string, string, string)[] Parents)[] Through =
    [
        .. Children("tickets", "ticket_id",
            "ai_jobs", "ai_ticket_insights", "ai_triage_suggestions", "approval_decisions", "approval_processes", "connector_calls",
            "custom_records", "customer_voice_records", "incidents", "major_incident_updates", "outbound_emails", "payments", "problems",
            "changes", "request_tasks", "script_runs", "service_requests", "sla_alerts", "ticket_comment_mentions", "ticket_comments",
            "ticket_form_responses", "ticket_slas", "voice_notes"),
        ("ai_duplicate_candidates", [("ticket_id", "tickets", "id"), ("candidate_id", "tickets", "id")]),
        ("cab_agenda_items", [("change_id", "tickets", "id")]),
        ("cab_votes", [("item_id", "cab_agenda_items", "id")]),
        ("change_links", [("change_id", "tickets", "id"), ("ticket_id", "tickets", "id")]),
        ("problem_incidents", [("problem_id", "tickets", "id"), ("incident_id", "tickets", "id")]),
        ("problem_articles", [("problem_id", "tickets", "id")]),
        ("problem_suggestion_incidents", [("suggestion_id", "problem_suggestions", "id"), ("incident_id", "tickets", "id")]),
        ("known_errors", [("problem_id", "tickets", "id")]),
        ("incident_reviews", [("incident_id", "tickets", "id")]),
        ("review_actions", [("review_id", "incident_reviews", "id")]),
        ("improvement_item_tickets", [("item_id", "improvement_items", "id"), ("ticket_id", "tickets", "id")]),
        ("voice_theme_records", [("theme_id", "voice_themes", "id"), ("ticket_id", "tickets", "id")]),
        ("payment_attempts", [("payment_id", "payments", "id")]),
        ("payment_refunds", [("payment_id", "payments", "id")]),
        ("document_exports", [("entity_id", "tickets", "id"), ("requested_by_id", "users", "id")]),

        // Files, screen recordings among them (task S1): of a ticket, an article, a service or a chat, else of who sent them.
        ("ticket_attachments",
            [("ticket_id", "tickets", "id"), ("article_id", "kb_articles", "id"), ("chat_session_id", "chat_sessions", "id"),
             ("service_id", "catalog_services", "id"), ("uploaded_by_id", "users", "id")]),
        ("ticket_attachment_contents", [("attachment_id", "ticket_attachments", "id")]),

        // Chats, messaging, email and co-browse (task S2): the session and every relayed batch.
        ("chat_messages", [("session_id", "chat_sessions", "id")]),
        ("cobrowse_sessions", [("requester_id", "users", "id"), ("ticket_id", "tickets", "id"), ("chat_session_id", "chat_sessions", "id")]),
        ("cobrowse_events", [("session_id", "cobrowse_sessions", "id")]),
        ("messaging_contacts", [("channel_id", "messaging_channels", "id"), ("user_id", "users", "id")]),
        ("channel_messages", [("channel_id", "messaging_channels", "id"), ("contact_id", "messaging_contacts", "id"), ("ticket_id", "tickets", "id")]),
        ("inbound_emails", [("mailbox_id", "mailboxes", "id"), ("ticket_id", "tickets", "id")]),

        // Items and assets.
        ("assets", [("configuration_item_id", "configuration_items", "id")]),
        ("asset_contract_items", [("contract_id", "asset_contracts", "id"), ("configuration_item_id", "configuration_items", "id")]),
        ("ci_installed_software", [("configuration_item_id", "configuration_items", "id")]),
        ("ci_relationships",
            [("source_id", "configuration_items", "id"), ("target_ci_id", "configuration_items", "id"), ("target_user_id", "users", "id"),
             ("target_customer_group_id", "customer_groups", "id"), ("target_department_id", "departments", "id")]),
        ("ci_source_records", [("source_id", "ci_discovery_sources", "id")]),
        ("ci_review_items", [("configuration_item_id", "configuration_items", "id"), ("other_item_id", "configuration_items", "id"), ("source_record_id", "ci_source_records", "id")]),
        ("ticket_configuration_items", [("ticket_id", "tickets", "id"), ("configuration_item_id", "configuration_items", "id")]),
        ("alert_inbox", [("source_id", "monitoring_sources", "id")]),
        ("monitoring_alerts", [("source_id", "monitoring_sources", "id"), ("group_id", "alert_groups", "id")]),

        // The status page.
        ("status_incident_updates", [("status_incident_id", "status_incidents", "id")]),
        ("status_deliveries", [("subscriber_id", "status_subscribers", "id")]),

        // People.
        .. Children("users", "user_id",
            "account_setup_links", "consent_records", "notification_preferences", "push_subscriptions", "survey_invitations", "user_roles", "user_skills"),
        ("data_subject_requests", [("subject_id", "users", "id")]),
        ("proactive_runs", [("person_id", "users", "id")]),
        ("notifications", [("recipient_id", "users", "id"), ("ticket_id", "tickets", "id")]),
        ("notification_deliveries", [("recipient_id", "users", "id"), ("notification_id", "notifications", "id")]),
        ("push_deliveries", [("recipient_id", "users", "id"), ("notification_id", "notifications", "id")]),
        ("report_schedule_recipients", [("schedule_id", "report_schedules", "id")]),
        ("report_deliveries", [("schedule_id", "report_schedules", "id")]),

        // Settings that belong to a client's or the organisation's own.
        ("business_calendar_holidays", [("calendar_id", "business_calendars", "id")]),
        ("business_calendar_periods", [("calendar_id", "business_calendars", "id")]),
        ("customer_group_members", [("group_id", "customer_groups", "id"), ("user_id", "users", "id")]),
        ("sla_policy_targets", [("policy_id", "sla_policies", "id")]),
        ("sla_escalations", [("policy_id", "sla_policies", "id")]),
        ("catalog_editors", [("catalog_id", "service_catalogs", "id")]),
        ("catalog_service_versions", [("service_id", "catalog_services", "id")]),
        ("kb_article_versions", [("article_id", "kb_articles", "id")]),
        ("kb_article_views", [("article_id", "kb_articles", "id")]),
        ("kb_feedback", [("article_id", "kb_articles", "id"), ("user_id", "users", "id")]),
    ];

    private static IEnumerable<(string, (string, string, string)[])> Children(string parent, string column, params string[] tables) =>
        tables.Select(t => (t, new[] { (column, parent, "id") }));

    private static void AddClientIsolation(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION zelvo_clients_all() RETURNS boolean LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT COALESCE(current_setting('zelvo.client_scope', true), '') = 'all' $$;

            CREATE FUNCTION zelvo_clients_only() RETURNS boolean LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT COALESCE(current_setting('zelvo.client_scope', true), '') LIKE 'only:%' $$;

            CREATE FUNCTION zelvo_client_ids() RETURNS uuid[] LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT CASE WHEN s = 'all' THEN '{}'::uuid[]
                           ELSE string_to_array(NULLIF(regexp_replace(s, '^only:', ''), ''), ',')::uuid[] END
               FROM (SELECT COALESCE(current_setting('zelvo.client_scope', true), '') AS s) x $$;

            -- The same narrowed by zelvo.client_focus: '' (none), 'own' or one client.
            CREATE FUNCTION zelvo_records_all() RETURNS boolean LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT zelvo_clients_all() AND COALESCE(current_setting('zelvo.client_focus', true), '') = '' $$;

            CREATE FUNCTION zelvo_records_own() RETURNS boolean LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT NOT zelvo_clients_only() AND COALESCE(current_setting('zelvo.client_focus', true), '') IN ('', 'own') $$;

            CREATE FUNCTION zelvo_records_ids() RETURNS uuid[] LANGUAGE sql STABLE PARALLEL SAFE AS
            $$ SELECT CASE WHEN f = '' THEN zelvo_client_ids()
                           WHEN f = 'own' THEN '{}'::uuid[]
                           WHEN zelvo_clients_all() OR f::uuid = ANY(zelvo_client_ids()) THEN ARRAY[f::uuid]
                           ELSE '{}'::uuid[] END
               FROM (SELECT COALESCE(current_setting('zelvo.client_focus', true), '') AS f) x $$;

            -- The client of a new row: the one given, else its requester's, parent's or source's
            -- (looked up in every client, so a row can never lose the client of what it hangs on),
            -- else the client a session limited to one client works for.
            CREATE FUNCTION zelvo_fill_client() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE
                scope text := COALESCE(current_setting('zelvo.client_scope', true), '');
                focus text := COALESCE(current_setting('zelvo.client_focus', true), '');
                given uuid;
                parent uuid;
                found_client uuid;
                i int := 1;
            BEGIN
                EXECUTE format('SELECT ($1).%I', TG_ARGV[0]) INTO given USING NEW;
                IF given IS NOT NULL THEN
                    RETURN NEW;
                END IF;
                IF scope <> 'all' OR focus <> '' THEN
                    PERFORM set_config('zelvo.client_scope', 'all', true), set_config('zelvo.client_focus', '', true);
                END IF;
                WHILE found_client IS NULL AND i < TG_NARGS LOOP
                    EXECUTE format('SELECT ($1).%I', TG_ARGV[i]) INTO parent USING NEW;
                    IF parent IS NOT NULL THEN
                        EXECUTE format('SELECT client_id FROM %I WHERE id = $1', TG_ARGV[i + 1]) INTO found_client USING parent;
                    END IF;
                    i := i + 2;
                END LOOP;
                IF scope <> 'all' OR focus <> '' THEN
                    PERFORM set_config('zelvo.client_scope', scope, true), set_config('zelvo.client_focus', focus, true);
                END IF;
                IF found_client IS NULL AND scope ~ '^only:[^,]+$' THEN
                    found_client := substr(scope, 6)::uuid;
                END IF;
                IF found_client IS NOT NULL THEN
                    NEW := jsonb_populate_record(NEW, jsonb_build_object(TG_ARGV[0], found_client));
                END IF;
                RETURN NEW;
            END
            $$;

            -- The audit chain continues from the tenant's last entry, whichever client it is about.
            CREATE OR REPLACE FUNCTION zelvo_audit_events_chain() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE
                last_sequence bigint;
                last_hash bytea;
                scope text := COALESCE(current_setting('zelvo.client_scope', true), '');
                focus text := COALESCE(current_setting('zelvo.client_focus', true), '');
            BEGIN
                PERFORM pg_advisory_xact_lock(hashtextextended('zelvo.audit:' || NEW.tenant_id::text, 0));
                IF scope <> 'all' OR focus <> '' THEN
                    PERFORM set_config('zelvo.client_scope', 'all', true), set_config('zelvo.client_focus', '', true);
                END IF;
                SELECT a.sequence, a.hash INTO last_sequence, last_hash
                  FROM audit_events a
                 WHERE a.tenant_id = NEW.tenant_id
                 ORDER BY a.sequence DESC
                 LIMIT 1;
                IF scope <> 'all' OR focus <> '' THEN
                    PERFORM set_config('zelvo.client_scope', scope, true), set_config('zelvo.client_focus', focus, true);
                END IF;
                NEW.sequence := COALESCE(last_sequence, 0) + 1;
                NEW.previous_hash := last_hash;
                NEW.occurred_at := clock_timestamp();
                NEW.hash := zelvo_audit_hash(NEW);
                RETURN NEW;
            END
            $$;

            -- The client of an audit entry is part of its hashed metadata; this column only reads it.
            ALTER TABLE audit_events ADD COLUMN client_id uuid GENERATED ALWAYS AS ((metadata ->> 'clientId')::uuid) STORED;
            CREATE INDEX ix_audit_events_tenant_id_client_id ON audit_events (tenant_id, client_id, sequence) WHERE client_id IS NOT NULL;
            CREATE POLICY client_isolation ON audit_events AS RESTRICTIVE FOR SELECT
                USING ((SELECT zelvo_records_all()) OR client_id = ANY((SELECT zelvo_records_ids())::uuid[]) OR (client_id IS NULL AND (SELECT zelvo_records_own())));

            CREATE POLICY client_isolation ON clients AS RESTRICTIVE
                USING ((SELECT zelvo_clients_all()) OR id = ANY((SELECT zelvo_client_ids())::uuid[]));
            """);
        migrationBuilder.EnableTenantIsolation("clients");
        migrationBuilder.EnableTenantIsolation("client_access");

        migrationBuilder.EnableClientShared("users");
        migrationBuilder.EnableClientShared("sla_policies", [("customer_group_id", "customer_groups")]);
        foreach (var table in Shared)
        {
            migrationBuilder.EnableClientShared(table);
        }

        migrationBuilder.EnableClientOffered("service_catalogs");
        migrationBuilder.EnableClientOffered("catalog_services");
        migrationBuilder.EnableClientOffered("kb_articles");
        migrationBuilder.EnableClientRecords("mailboxes", column: "served_client_id");
        foreach (var (table, fillFrom) in Records)
        {
            migrationBuilder.EnableClientRecords(table, fillFrom);
        }

        foreach (var (table, parents) in Through)
        {
            migrationBuilder.EnableClientThrough(table, parents);
        }
    }

    private static void RemoveClientIsolation(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DO $$
            DECLARE r record;
            BEGIN
                FOR r IN SELECT p.polrelid::regclass AS t, p.polname FROM pg_policy p WHERE p.polname IN ('client_isolation', 'client_isolation_delete') LOOP
                    EXECUTE format('DROP POLICY %I ON %s', r.polname, r.t);
                END LOOP;
                FOR r IN SELECT g.tgrelid::regclass AS t, g.tgname FROM pg_trigger g JOIN pg_proc f ON f.oid = g.tgfoid WHERE f.proname = 'zelvo_fill_client' LOOP
                    EXECUTE format('DROP TRIGGER %I ON %s', r.tgname, r.t);
                END LOOP;
            END
            $$;
            ALTER TABLE audit_events DROP COLUMN client_id;
            DROP FUNCTION zelvo_fill_client();
            DROP FUNCTION zelvo_records_ids();
            DROP FUNCTION zelvo_records_own();
            DROP FUNCTION zelvo_records_all();
            DROP FUNCTION zelvo_client_ids();
            DROP FUNCTION zelvo_clients_only();
            DROP FUNCTION zelvo_clients_all();
            """);
}
