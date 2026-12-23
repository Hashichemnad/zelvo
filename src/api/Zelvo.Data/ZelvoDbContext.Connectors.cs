using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Connectors;
using Zelvo.Data.Directory;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Connectors and monitoring alerts (module 14, task E7) and event management (module 22, task N1).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Identity, CRM and REST connectors.</summary>
    public DbSet<Connector> Connectors => Set<Connector>();

    /// <summary>Zelvo records and their counterparts in connected systems.</summary>
    public DbSet<ConnectorLink> ConnectorLinks => Set<ConnectorLink>();

    /// <summary>Outgoing connector calls (outbox).</summary>
    public DbSet<ConnectorCall> ConnectorCalls => Set<ConnectorCall>();

    /// <summary>Monitoring tools that send alerts.</summary>
    public DbSet<MonitoringSource> MonitoringSources => Set<MonitoringSource>();

    /// <summary>Alerts and their incidents.</summary>
    public DbSet<MonitoringAlert> MonitoringAlerts => Set<MonitoringAlert>();

    /// <summary>Task N1: groups of related alerts.</summary>
    public DbSet<AlertGroup> AlertGroups => Set<AlertGroup>();

    /// <summary>Task N1: event rules.</summary>
    public DbSet<EventRule> EventRules => Set<EventRule>();

    /// <summary>Task N2: manual maintenance windows.</summary>
    public DbSet<MaintenanceWindow> MaintenanceWindows => Set<MaintenanceWindow>();

    /// <summary>Task N1: alerts read from emails, waiting for the event job.</summary>
    public DbSet<AlertInboxEntry> AlertInbox => Set<AlertInboxEntry>();

    private static void ConfigureConnectors(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Connector>(connector =>
        {
            connector.ToTable("connectors", table =>
            {
                table.HasCheckConstraint("ck_connectors_kind", EnumCheck("kind", Enum.GetNames<ConnectorKind>()));
                table.HasCheckConstraint("ck_connectors_sync_minutes", "sync_minutes BETWEEN 5 AND 10080");
            });
            connector.HasKey(c => c.Id);
            connector.Property(c => c.Id).ValueGeneratedNever();
            connector.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
            connector.HasOne<UserAccount>().WithMany().HasForeignKey(c => c.SystemUserId).OnDelete(DeleteBehavior.SetNull);
            connector.Property(c => c.Name).HasMaxLength(Connector.NameMaxLength);
            connector.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            connector.Property(c => c.Settings).HasColumnType("jsonb");
            connector.Property(c => c.LastSyncStats).HasColumnType("jsonb");
            connector.Property(c => c.SyncCursor).HasMaxLength(4000);
            connector.Property(c => c.LastError).HasMaxLength(Connector.ErrorMaxLength);
            connector.Property(c => c.Version).IsRowVersion();
            connector.HasIndex(c => new { c.TenantId, c.Kind });
            connector.HasIndex(c => new { c.Active, c.NextSyncAt });
        });

        modelBuilder.Entity<ConnectorLink>(link =>
        {
            link.ToTable("connector_links", table =>
                table.HasCheckConstraint("ck_connector_links_entity", EnumCheck("entity", Enum.GetNames<ConnectorEntity>())));
            link.HasKey(l => l.Id);
            link.Property(l => l.Id).UseIdentityAlwaysColumn();
            link.HasOne<Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<Connector>().WithMany().HasForeignKey(l => l.ConnectorId).OnDelete(DeleteBehavior.Cascade);
            link.Property(l => l.Entity).HasConversion<string>().HasMaxLength(20);
            link.Property(l => l.ExternalId).HasMaxLength(ConnectorLink.ExternalIdMaxLength);
            // One counterpart per record and connector, both ways.
            link.HasIndex(l => new { l.ConnectorId, l.Entity, l.ExternalId }).IsUnique();
            link.HasIndex(l => new { l.ConnectorId, l.Entity, l.ZelvoId }).IsUnique();
            link.HasIndex(l => new { l.TenantId, l.Entity, l.ZelvoId });
        });

        modelBuilder.Entity<ConnectorCall>(call =>
        {
            call.ToTable("connector_calls", table =>
            {
                table.HasCheckConstraint("ck_connector_calls_kind", EnumCheck("kind", Enum.GetNames<ConnectorCallKind>()));
                table.HasCheckConstraint("ck_connector_calls_status", EnumCheck("status", Enum.GetNames<ConnectorCallStatus>()));
            });
            call.HasKey(c => c.Id);
            call.Property(c => c.Id).UseIdentityAlwaysColumn();
            call.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
            call.HasOne<Connector>().WithMany().HasForeignKey(c => c.ConnectorId).OnDelete(DeleteBehavior.Cascade);
            call.HasOne<Ticket>().WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
            call.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            call.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            call.Property(c => c.Operation).HasMaxLength(ConnectorCall.OperationMaxLength);
            call.Property(c => c.Error).HasMaxLength(ConnectorCall.ErrorMaxLength);
            call.HasIndex(c => new { c.TenantId, c.Status, c.NextAttemptAt });
            call.HasIndex(c => new { c.TenantId, c.ConnectorId, c.CreatedAt });
        });

        modelBuilder.Entity<MonitoringSource>(source =>
        {
            source.ToTable("monitoring_sources", table =>
                table.HasCheckConstraint("ck_monitoring_sources_format", EnumCheck("format", Enum.GetNames<AlertFormat>())));
            source.HasKey(s => s.Id);
            source.Property(s => s.Id).ValueGeneratedNever();
            source.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            source.HasOne<Channels.Mailbox>().WithMany().HasForeignKey(s => s.MailboxId).OnDelete(DeleteBehavior.SetNull);
            source.HasIndex(s => s.MailboxId);
            source.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.SystemUserId).OnDelete(DeleteBehavior.Restrict);
            source.Property(s => s.Name).HasMaxLength(MonitoringSource.NameMaxLength);
            source.Property(s => s.Format).HasConversion<string>().HasMaxLength(20);
            source.Property(s => s.Mapping).HasColumnType("jsonb");
            source.Property(s => s.TokenHash).HasMaxLength(64).IsFixedLength();
            source.Property(s => s.Version).IsRowVersion();
            source.HasIndex(s => s.TenantId);
        });

        modelBuilder.Entity<MonitoringAlert>(alert =>
        {
            alert.ToTable("monitoring_alerts", table =>
            {
                table.HasCheckConstraint("ck_monitoring_alerts_state", EnumCheck("state", Enum.GetNames<AlertState>()));
                table.HasCheckConstraint("ck_monitoring_alerts_severity", EnumCheck("severity", Enum.GetNames<AlertSeverity>()));
                table.HasCheckConstraint("ck_monitoring_alerts_ci_match", EnumCheck("ci_match", Enum.GetNames<CiMatch>()));
                table.HasCheckConstraint("ck_monitoring_alerts_labels", "jsonb_typeof(labels) = 'object'");
                table.HasCheckConstraint("ck_monitoring_alerts_levels", "impact BETWEEN 1 AND 3 AND urgency BETWEEN 1 AND 3");
            });
            alert.HasKey(a => a.Id);
            alert.Property(a => a.Id).UseIdentityAlwaysColumn();
            alert.HasOne<Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Restrict);
            alert.HasOne<MonitoringSource>().WithMany().HasForeignKey(a => a.SourceId).OnDelete(DeleteBehavior.Cascade);
            alert.HasOne<Ticket>().WithMany().HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.SetNull);
            alert.HasOne<AlertGroup>().WithMany().HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.SetNull);
            alert.HasOne<Cmdb.ConfigurationItem>().WithMany().HasForeignKey(a => a.ConfigurationItemId).OnDelete(DeleteBehavior.SetNull);
            alert.Property(a => a.Key).HasMaxLength(MonitoringAlert.KeyMaxLength);
            alert.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
            alert.Property(a => a.Severity).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AlertSeverity.Medium).HasSentinel(AlertSeverity.Medium);
            alert.Property(a => a.SeverityText).HasMaxLength(100);
            alert.Property(a => a.Impact).HasDefaultValue(2).HasSentinel(2);
            alert.Property(a => a.Urgency).HasDefaultValue(2).HasSentinel(2);
            alert.Property(a => a.Summary).HasMaxLength(MonitoringAlert.SummaryMaxLength).HasDefaultValue(string.Empty);
            alert.Property(a => a.Description).HasMaxLength(MonitoringAlert.DescriptionMaxLength);
            alert.Property(a => a.Labels).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");
            alert.Property(a => a.Host).HasMaxLength(MonitoringAlert.HostMaxLength);
            alert.Property(a => a.IpAddress).HasMaxLength(MonitoringAlert.HostMaxLength);
            alert.Property(a => a.ResourceId).HasMaxLength(MonitoringAlert.HostMaxLength);
            alert.Property(a => a.CiMatch).HasConversion<string>().HasMaxLength(20).HasDefaultValue(CiMatch.None).HasSentinel(CiMatch.None);
            // One open alert per key: firing again counts up (task N1: acknowledged and suppressed alerts are open too).
            alert.HasIndex(a => new { a.SourceId, a.Key }).IsUnique().HasFilter("state <> 'Cleared'");
            alert.HasIndex(a => new { a.TenantId, a.TicketId });
            alert.HasIndex(a => a.GroupId);
            alert.HasIndex(a => a.ConfigurationItemId);
            alert.HasIndex(a => new { a.SourceId, a.Key, a.ClearedAt });
            // Task N2: maintenance windows.
            alert.HasOne<Ticket>().WithMany().HasForeignKey(a => a.SuppressedByChangeId).OnDelete(DeleteBehavior.SetNull);
            alert.HasOne<MaintenanceWindow>().WithMany().HasForeignKey(a => a.SuppressedByWindowId).OnDelete(DeleteBehavior.SetNull);
            alert.HasIndex(a => a.SuppressedByChangeId);
            alert.HasIndex(a => a.SuppressedByWindowId);
        });

        // Task N1: event management (module 22).
        modelBuilder.Entity<AlertGroup>(group =>
        {
            group.ToTable("alert_groups", table =>
            {
                table.HasCheckConstraint("ck_alert_groups_state", EnumCheck("state", Enum.GetNames<AlertGroupState>()));
                table.HasCheckConstraint("ck_alert_groups_severity", EnumCheck("severity", Enum.GetNames<AlertSeverity>()));
                table.HasCheckConstraint("ck_alert_groups_outcome", EnumCheck("outcome", Enum.GetNames<AlertGroupOutcome>()));
            });
            group.HasKey(g => g.Id);
            group.Property(g => g.Id).ValueGeneratedNever();
            group.HasOne<Tenant>().WithMany().HasForeignKey(g => g.TenantId).OnDelete(DeleteBehavior.Restrict);
            group.HasOne<Cmdb.ConfigurationItem>().WithMany().HasForeignKey(g => g.RootConfigurationItemId).OnDelete(DeleteBehavior.SetNull);
            group.HasOne<EventRule>().WithMany().HasForeignKey(g => g.RuleId).OnDelete(DeleteBehavior.SetNull);
            group.HasOne<Ticket>().WithMany().HasForeignKey(g => g.TicketId).OnDelete(DeleteBehavior.SetNull);
            group.HasOne<UserAccount>().WithMany().HasForeignKey(g => g.AcknowledgedById).OnDelete(DeleteBehavior.SetNull);
            group.Property(g => g.Title).HasMaxLength(AlertGroup.TitleMaxLength);
            group.Property(g => g.Severity).HasConversion<string>().HasMaxLength(20);
            group.Property(g => g.State).HasConversion<string>().HasMaxLength(20);
            group.Property(g => g.Outcome).HasConversion<string>().HasMaxLength(20);
            group.Property(g => g.Host).HasMaxLength(MonitoringAlert.HostMaxLength);
            group.Property(g => g.AcknowledgeNote).HasMaxLength(AlertGroup.NoteMaxLength);
            group.Property(g => g.Version).IsRowVersion();
            group.HasIndex(g => new { g.TenantId, g.State, g.LastAlertAt });
            group.HasIndex(g => g.TicketId);
            group.HasIndex(g => g.RuleId);
            group.HasIndex(g => g.RootConfigurationItemId);
            group.HasIndex(g => g.AcknowledgedById);
        });

        modelBuilder.Entity<EventRule>(rule =>
        {
            rule.ToTable("event_rules", table =>
            {
                table.HasCheckConstraint("ck_event_rules_match", EnumCheck("match", Enum.GetNames<Workflows.ConditionMatch>()));
                table.HasCheckConstraint("ck_event_rules_action", EnumCheck("action", Enum.GetNames<EventRuleAction>()));
                table.HasCheckConstraint("ck_event_rules_priority", "priority IS NULL OR priority BETWEEN 1 AND 5");
                table.HasCheckConstraint("ck_event_rules_conditions", "jsonb_typeof(conditions) = 'array'");
                table.HasCheckConstraint("ck_event_rules_recipients", "jsonb_typeof(recipients) = 'array'");
            });
            rule.HasKey(r => r.Id);
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            rule.HasOne<SupportGroup>().WithMany().HasForeignKey(r => r.GroupId).OnDelete(DeleteBehavior.Restrict);
            rule.HasOne<Category>().WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
            rule.HasOne<Location>().WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.Restrict);
            rule.HasOne<Runbooks.Runbook>().WithMany().HasForeignKey(r => r.RunbookId).OnDelete(DeleteBehavior.Restrict);
            rule.HasIndex(r => r.RunbookId);
            rule.ConfigureLocalizedText(r => r.Name, "name", EventRule.NameMaxLength);
            rule.Property(r => r.Match).HasConversion<string>().HasMaxLength(10);
            rule.Property(r => r.Action).HasConversion<string>().HasMaxLength(20);
            rule.Property(r => r.Conditions).HasColumnType("jsonb");
            rule.Property(r => r.Recipients).HasColumnType("jsonb");
            rule.Property(r => r.Version).IsRowVersion();
            rule.HasIndex(r => new { r.TenantId, r.Position });
            rule.HasIndex(r => r.GroupId);
            rule.HasIndex(r => r.CategoryId);
            rule.HasIndex(r => r.LocationId);
        });

        modelBuilder.Entity<MaintenanceWindow>(window =>
        {
            window.ToTable("maintenance_windows", table =>
            {
                table.HasCheckConstraint("ck_maintenance_windows_period", "ends_at > starts_at");
                table.HasCheckConstraint("ck_maintenance_windows_items", "jsonb_typeof(configuration_item_ids) = 'array'");
                table.HasCheckConstraint("ck_maintenance_windows_classes", "jsonb_typeof(class_ids) = 'array'");
            });
            window.HasKey(w => w.Id);
            window.Property(w => w.Id).ValueGeneratedNever();
            window.HasOne<Tenant>().WithMany().HasForeignKey(w => w.TenantId).OnDelete(DeleteBehavior.Restrict);
            window.HasOne<UserAccount>().WithMany().HasForeignKey(w => w.CreatedById).OnDelete(DeleteBehavior.SetNull);
            window.ConfigureLocalizedText(w => w.Title, "title", MaintenanceWindow.TitleMaxLength);
            window.Property(w => w.Reason).HasMaxLength(MaintenanceWindow.ReasonMaxLength);
            window.Property(w => w.ConfigurationItemIds).HasColumnType("jsonb");
            window.Property(w => w.ClassIds).HasColumnType("jsonb");
            window.Property(w => w.Version).IsRowVersion();
            window.HasIndex(w => new { w.TenantId, w.EndsAt });
            window.HasIndex(w => w.CreatedById);
        });

        modelBuilder.Entity<AlertInboxEntry>(entry =>
        {
            entry.ToTable("alert_inbox", table => table.HasCheckConstraint("ck_alert_inbox_alerts", "jsonb_typeof(alerts) = 'array'"));
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).UseIdentityAlwaysColumn();
            entry.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
            entry.HasOne<MonitoringSource>().WithMany().HasForeignKey(e => e.SourceId).OnDelete(DeleteBehavior.Cascade);
            entry.Property(e => e.Alerts).HasColumnType("jsonb");
            entry.Property(e => e.Error).HasMaxLength(1000);
            entry.HasIndex(e => new { e.TenantId, e.ProcessedAt, e.Id });
            entry.HasIndex(e => e.SourceId);
        });
    }
}
