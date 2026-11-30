using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>The public status page (module 26, task N3).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Components of the status page.</summary>
    public DbSet<StatusComponent> StatusComponents => Set<StatusComponent>();

    /// <summary>Status incidents and maintenance notices.</summary>
    public DbSet<StatusIncident> StatusIncidents => Set<StatusIncident>();

    /// <summary>Their updates.</summary>
    public DbSet<StatusIncidentUpdate> StatusIncidentUpdates => Set<StatusIncidentUpdate>();

    /// <summary>Task N4: subscribers of the status page.</summary>
    public DbSet<StatusSubscriber> StatusSubscribers => Set<StatusSubscriber>();

    /// <summary>Task N4: messages to subscribers.</summary>
    public DbSet<StatusDelivery> StatusDeliveries => Set<StatusDelivery>();

    /// <summary>Task N4: the static copy's publication state per tenant.</summary>
    public DbSet<StatusSnapshot> StatusSnapshots => Set<StatusSnapshot>();

    private static void ConfigureStatusPage(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StatusSubscriber>(subscriber =>
        {
            subscriber.ToTable("status_subscribers", table =>
            {
                table.HasCheckConstraint("ck_status_subscribers_channel", EnumCheck("channel", Enum.GetNames<SubscriptionChannel>()));
                table.HasCheckConstraint("ck_status_subscribers_state", EnumCheck("state", Enum.GetNames<SubscriberState>()));
                table.HasCheckConstraint("ck_status_subscribers_language", "language IN ('en', 'ar')");
                table.HasCheckConstraint("ck_status_subscribers_components", "jsonb_typeof(component_ids) = 'array'");
            });
            subscriber.HasKey(s => s.Id);
            subscriber.Property(s => s.Id).ValueGeneratedNever();
            subscriber.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            subscriber.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            subscriber.Property(s => s.Channel).HasConversion<string>().HasMaxLength(20);
            subscriber.Property(s => s.State).HasConversion<string>().HasMaxLength(20);
            subscriber.Property(s => s.Address).HasMaxLength(StatusSubscriber.AddressMaxLength);
            subscriber.Property(s => s.Language).HasMaxLength(2);
            subscriber.Property(s => s.ComponentIds).HasColumnType("jsonb");
            subscriber.Property(s => s.ConfirmationHash).HasMaxLength(64);
            subscriber.Property(s => s.UnsubscribeToken).HasMaxLength(64);
            subscriber.HasIndex(s => new { s.TenantId, s.Channel, s.Address }).IsUnique();
            subscriber.HasIndex(s => s.UnsubscribeToken).IsUnique();
            subscriber.HasIndex(s => s.ConfirmationHash);
        });

        modelBuilder.Entity<StatusDelivery>(delivery =>
        {
            delivery.ToTable("status_deliveries", table =>
            {
                table.HasCheckConstraint("ck_status_deliveries_kind", EnumCheck("kind", Enum.GetNames<StatusDeliveryKind>()));
                table.HasCheckConstraint("ck_status_deliveries_status", EnumCheck("status", Enum.GetNames<StatusDeliveryStatus>()));
            });
            delivery.HasKey(d => d.Id);
            delivery.Property(d => d.Id).ValueGeneratedNever();
            delivery.HasOne<Tenant>().WithMany().HasForeignKey(d => d.TenantId).OnDelete(DeleteBehavior.Restrict);
            delivery.HasOne<StatusSubscriber>().WithMany().HasForeignKey(d => d.SubscriberId).OnDelete(DeleteBehavior.Cascade);
            delivery.HasOne<StatusIncidentUpdate>().WithMany().HasForeignKey(d => d.UpdateId).OnDelete(DeleteBehavior.Cascade);
            delivery.Property(d => d.Kind).HasConversion<string>().HasMaxLength(20);
            delivery.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            delivery.Property(d => d.Code).HasMaxLength(10);
            delivery.Property(d => d.Token).HasMaxLength(64);
            delivery.Property(d => d.Error).HasMaxLength(StatusDelivery.ErrorMaxLength);
            delivery.HasIndex(d => new { d.TenantId, d.Status, d.NextAttemptAt });
            delivery.HasIndex(d => new { d.SubscriberId, d.UpdateId });
        });

        modelBuilder.Entity<StatusSnapshot>(snapshot =>
        {
            snapshot.ToTable("status_snapshots");
            snapshot.HasKey(s => s.TenantId);
            snapshot.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            snapshot.Property(s => s.ContentHash).HasMaxLength(64);
            snapshot.Property(s => s.Error).HasMaxLength(StatusSnapshot.ErrorMaxLength);
        });

        modelBuilder.Entity<StatusComponent>(component =>
        {
            component.ToTable("status_components", table =>
            {
                table.HasCheckConstraint("ck_status_components_status", EnumCheck("status", Enum.GetNames<ComponentStatus>()));
                table.HasCheckConstraint("ck_status_components_suggested", "suggested_status IS NULL OR " + EnumCheck("suggested_status", Enum.GetNames<ComponentStatus>()));
                table.HasCheckConstraint("ck_status_components_dismissed", "dismissed_status IS NULL OR " + EnumCheck("dismissed_status", Enum.GetNames<ComponentStatus>()));
                table.HasCheckConstraint("ck_status_components_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
            });
            component.HasKey(c => c.Id);
            component.Property(c => c.Id).ValueGeneratedNever();
            component.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
            component.HasOne<ConfigurationItem>().WithMany().HasForeignKey(c => c.ConfigurationItemId).OnDelete(DeleteBehavior.Cascade);
            component.HasOne<UserAccount>().WithMany().HasForeignKey(c => c.StatusChangedById).OnDelete(DeleteBehavior.SetNull);
            component.HasOne<Ticket>().WithMany().HasForeignKey(c => c.SuggestedByTicketId).OnDelete(DeleteBehavior.SetNull);
            component.ConfigureLocalizedText(c => c.Name, "name", StatusComponent.NameMaxLength);
            component.ConfigureLocalizedText(c => c.Description, "description", StatusComponent.DescriptionMaxLength);
            component.ConfigureLocalizedText(c => c.Group, "group", StatusComponent.NameMaxLength);
            component.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            component.Property(c => c.SuggestedStatus).HasConversion<string>().HasMaxLength(20);
            component.Property(c => c.DismissedStatus).HasConversion<string>().HasMaxLength(20);
            component.Property(c => c.Version).IsRowVersion();
            component.HasIndex(c => new { c.TenantId, c.ConfigurationItemId }).IsUnique();
            component.HasIndex(c => new { c.TenantId, c.SortOrder });
        });

        modelBuilder.Entity<StatusIncident>(incident =>
        {
            incident.ToTable("status_incidents", table =>
            {
                table.HasCheckConstraint("ck_status_incidents_kind", EnumCheck("kind", Enum.GetNames<StatusIncidentKind>()));
                table.HasCheckConstraint("ck_status_incidents_state", EnumCheck("state", Enum.GetNames<StatusIncidentState>()));
                table.HasCheckConstraint("ck_status_incidents_impact", EnumCheck("impact", Enum.GetNames<ComponentStatus>()));
                table.HasCheckConstraint("ck_status_incidents_components", "jsonb_typeof(component_ids) = 'array'");
                table.HasCheckConstraint("ck_status_incidents_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                table.HasCheckConstraint("ck_status_incidents_schedule", "scheduled_end IS NULL OR scheduled_start IS NULL OR scheduled_end > scheduled_start");
            });
            incident.HasKey(i => i.Id);
            incident.Property(i => i.Id).ValueGeneratedNever();
            incident.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);
            incident.HasOne<Ticket>().WithMany().HasForeignKey(i => i.TicketId).OnDelete(DeleteBehavior.SetNull);
            incident.HasOne<UserAccount>().WithMany().HasForeignKey(i => i.CreatedById).OnDelete(DeleteBehavior.SetNull);
            incident.ConfigureLocalizedText(i => i.Title, "title", StatusIncident.TitleMaxLength);
            incident.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            incident.Property(i => i.State).HasConversion<string>().HasMaxLength(20);
            incident.Property(i => i.Impact).HasConversion<string>().HasMaxLength(20);
            incident.Property(i => i.ComponentIds).HasColumnType("jsonb");
            incident.Property(i => i.Version).IsRowVersion();
            incident.Ignore(i => i.IsOver);
            incident.HasIndex(i => new { i.TenantId, i.ResolvedAt });
            incident.HasIndex(i => i.TicketId);
        });

        modelBuilder.Entity<StatusIncidentUpdate>(update =>
        {
            update.ToTable("status_incident_updates", table =>
            {
                table.HasCheckConstraint("ck_status_incident_updates_state", EnumCheck("state", Enum.GetNames<StatusIncidentState>()));
                table.HasCheckConstraint("ck_status_incident_updates_body", "coalesce(length(btrim(body_en)), 0) + coalesce(length(btrim(body_ar)), 0) > 0");
            });
            update.HasKey(u => u.Id);
            update.Property(u => u.Id).ValueGeneratedNever();
            update.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
            update.HasOne<StatusIncident>().WithMany().HasForeignKey(u => u.StatusIncidentId).OnDelete(DeleteBehavior.Cascade);
            update.HasOne<MajorIncidentUpdate>().WithMany().HasForeignKey(u => u.MajorIncidentUpdateId).OnDelete(DeleteBehavior.SetNull);
            update.HasOne<UserAccount>().WithMany().HasForeignKey(u => u.PostedById).OnDelete(DeleteBehavior.SetNull);
            update.ConfigureLocalizedText(u => u.Body, "body", StatusIncidentUpdate.BodyMaxLength);
            update.Property(u => u.State).HasConversion<string>().HasMaxLength(20);
            update.HasIndex(u => new { u.StatusIncidentId, u.PostedAt });
        });
    }
}
