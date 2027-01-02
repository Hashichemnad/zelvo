namespace Zelvo.Data.Clients;

/// <summary>
/// Tenant-owned tables without a client policy, each with the reason (decision 6 of the Phase 4
/// plan). A test fails when a tenant-owned table has neither a <c>client_isolation</c> policy nor
/// a reason here, so a new table cannot forget the client partition.
/// </summary>
public static class ClientPartition
{
    private const string Config = "Set up by the organisation and shared by all its clients (decision 3); holds no client's records.";
    private const string Credentials = "Settings with credentials, read only with permissions that need every client (ClientAccessRules.NeedAllClients).";
    private const string Numbers = "A number series of the tenant; holds counts only.";
    private const string Staff = "About the organisation's own staff and their work, never a client's records.";
    private const string Pipeline = "A queue only background jobs read, with ids or masked content.";

    /// <summary>
    /// The tables whose rows belong to the client of what they hang on, each with the columns that
    /// point there: column, table and its key (task T1's policies; task T2 exports and erases by them).
    /// Tables of later tasks are added here with their migration.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<(string Column, string Table, string Key)>> HangsOn { get; } =
        Migrations.ClientMode.Through.Concat(Migrations.TimeAndBilling.Through).Concat(Migrations.RunbookClients.Through).ToDictionary(t => t.Table, t => (IReadOnlyList<(string, string, string)>)t.Parents, StringComparer.Ordinal);

    /// <summary>Table name to reason.</summary>
    public static IReadOnlyDictionary<string, string> WithoutClient { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Clients themselves and what the partition is made of.
        ["client_access"] = "Which staff and groups serve which client: ids only, needed by routing in every scope.",

        // Set-up shared by all clients.
        ["ai_feature_settings"] = Config,
        ["ai_model_prices"] = Config,
        ["ai_providers"] = Credentials,
        ["app_imports"] = Config,
        ["apps"] = Config,
        ["assignment_rules"] = Config,
        ["cab_meeting_members"] = Staff,
        ["cab_meetings"] = Staff,
        ["canned_responses"] = Config,
        ["catalog_service_templates"] = Config,
        ["categories"] = Config,
        ["change_board_members"] = Staff,
        ["change_boards"] = Staff,
        ["change_templates"] = Config,
        ["ci_classes"] = Config,
        ["ci_relationship_types"] = Config,
        ["consent_purposes"] = Config,
        ["data_list_items"] = Config,
        ["data_lists"] = Config,
        ["event_rules"] = Config,
        ["experience_targets"] = Config,
        ["field_set_versions"] = Config,
        ["field_sets"] = Config,
        ["form_versions"] = Config,
        ["forms"] = Config,
        ["identity_settings"] = Config,
        ["library_installs"] = Credentials,
        ["library_items"] = Config,
        ["library_packages"] = Config,
        ["mcp_agents"] = Config,
        ["mcp_servers"] = Credentials,
        ["notification_templates"] = Config,
        ["record_types"] = Config,
        ["role_default_grants"] = Config,
        ["role_field_rules"] = Config,
        ["role_permissions"] = Config,
        ["roles"] = Config,
        ["runbook_versions"] = Config,
        ["runbooks"] = Config,
        ["script_secrets"] = Credentials,
        ["script_versions"] = Config,
        ["scripts"] = Config,
        ["sender_domains"] = Credentials,
        ["skills"] = Config,
        ["support_group_members"] = Staff,
        ["support_group_rotation"] = Staff,
        ["support_groups"] = Config,
        ["surveys"] = Config,
        ["tenant_brandings"] = Config,
        ["tenant_data_keys"] = Credentials,
        ["tenant_settings"] = Config,
        ["virtual_agent_actions"] = Config,
        ["web_push_keys"] = Credentials,
        ["workflow_rules"] = Config,

        // Integrations, their own clients on the row, and logs that need every client to read.
        ["ai_calls"] = "The AI log: masked prompts, read only with ai.manage, which needs every client.",
        ["ai_translations"] = "A cache of translations keyed by the id of a text the caller has already been allowed to read.",
        ["api_clients"] = "Integrations name the clients they work for in client_access and client_ids.",
        ["connector_links"] = "Pairs of ids between Zelvo and another system, used only by background jobs.",
        ["integration_log"] = "Masked calls, read only with integrations.manage, which needs every client.",
        ["webhook_deliveries"] = "Read only with integrations.manage, which needs every client; made only for subscriptions that work for the record's client.",
        ["webhook_subscriptions"] = "Subscriptions name the clients they work for in client_access and client_ids.",
        ["payment_gateways"] = Credentials,
        ["payment_reconciliations"] = "The organisation's own daily settlement with its gateway, by reference.",

        // Number series.
        ["asset_tag_sequences"] = Numbers,
        ["ci_number_sequences"] = Numbers,
        ["improvement_number_sequences"] = Numbers,
        ["known_error_number_sequences"] = Numbers,
        ["review_number_sequences"] = Numbers,
        ["runbook_number_sequences"] = Numbers,
        ["ticket_number_sequences"] = Numbers,

        // Staff.
        ["saved_views"] = Staff,
        ["wellbeing_alerts"] = Staff,
        ["wellbeing_days"] = Staff,
        ["wellbeing_thresholds"] = Staff,

        // Background work.
        ["runbook_signals"] = Pipeline,
        ["search_index_states"] = Pipeline,
        ["search_outbox"] = Pipeline,
        ["status_snapshots"] = Pipeline,
    };
}
