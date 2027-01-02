using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Clients;
using Zelvo.Data.Directory;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data;

/// <summary>Clients of a multi-client tenant (module 30, tasks T1 to T3).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Clients of the tenant.</summary>
    public DbSet<ClientOrganisation> Clients => Set<ClientOrganisation>();

    /// <summary>Which people and groups serve which client.</summary>
    public DbSet<ClientAccess> ClientAccess => Set<ClientAccess>();

    /// <summary>Clients' own looks (task T2).</summary>
    public DbSet<Branding.ClientBranding> ClientBrandings => Set<Branding.ClientBranding>();

    /// <summary>Clients' own notification wording (task T2).</summary>
    public DbSet<Notifications.ClientNotificationTemplate> ClientNotificationTemplates => Set<Notifications.ClientNotificationTemplate>();

    /// <summary>Working time on tickets and tasks (task T3).</summary>
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();

    /// <summary>Running timers, one per person (task T3).</summary>
    public DbSet<TimeTimer> TimeTimers => Set<TimeTimer>();

    /// <summary>Hours a month clients' contracts cover (task T3).</summary>
    public DbSet<ClientContract> ClientContracts => Set<ClientContract>();

    private static void ConfigureClients(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TimeEntry>(entry =>
        {
            entry.ToTable("time_entries", table => table.HasCheckConstraint("ck_time_entries_minutes", "minutes BETWEEN 1 AND 1440"));
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
            entry.HasOne<Tickets.Ticket>().WithMany().HasForeignKey(e => e.TicketId).OnDelete(DeleteBehavior.Cascade);
            entry.HasOne<Catalog.RequestTask>().WithMany().HasForeignKey(e => e.TaskId).OnDelete(DeleteBehavior.SetNull);
            entry.HasOne<UserAccount>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Restrict);
            entry.Property(e => e.WorkType).HasMaxLength(TimeEntry.WorkTypeMaxLength);
            entry.Property(e => e.Note).HasMaxLength(TimeEntry.NoteMaxLength);
            entry.Property(e => e.Version).IsRowVersion();
            entry.HasIndex(e => new { e.TenantId, e.Date });
            entry.HasIndex(e => new { e.PersonId, e.Date });
        });

        modelBuilder.Entity<TimeTimer>(timer =>
        {
            timer.ToTable("time_timers");
            timer.HasKey(t => t.Id);
            timer.Property(t => t.Id).ValueGeneratedNever();
            timer.HasOne<Tenant>().WithMany().HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Restrict);
            timer.HasOne<Tickets.Ticket>().WithMany().HasForeignKey(t => t.TicketId).OnDelete(DeleteBehavior.Cascade);
            timer.HasOne<Catalog.RequestTask>().WithMany().HasForeignKey(t => t.TaskId).OnDelete(DeleteBehavior.SetNull);
            timer.HasOne<UserAccount>().WithMany().HasForeignKey(t => t.PersonId).OnDelete(DeleteBehavior.Cascade);
            timer.HasIndex(t => t.PersonId).IsUnique();
        });

        modelBuilder.Entity<ClientContract>(contract =>
        {
            contract.ToTable("client_contracts", table =>
            {
                table.HasCheckConstraint("ck_client_contracts_hours", "hours_per_month IS NULL OR hours_per_month BETWEEN 0 AND 100000");
                table.HasCheckConstraint("ck_client_contracts_month", "extract(day FROM from_month) = 1");
            });
            contract.HasKey(c => c.Id);
            contract.Property(c => c.Id).ValueGeneratedNever();
            contract.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
            contract.Property(c => c.ClientId).IsRequired();
            contract.Property(c => c.HoursPerMonth).HasPrecision(8, 2);
            contract.ConfigureLocalizedText(c => c.OverageNote, "overage_note", ClientContract.NoteMaxLength);
            contract.HasIndex(c => new { c.TenantId, c.ClientId, c.FromMonth }).IsUnique();
        });

        modelBuilder.Entity<Branding.ClientBranding>(branding =>
        {
            branding.ToTable("client_brandings");
            branding.HasKey(b => b.Id);
            branding.Property(b => b.Id).ValueGeneratedNever();
            branding.HasOne<Tenant>().WithMany().HasForeignKey(b => b.TenantId).OnDelete(DeleteBehavior.Restrict);
            branding.HasOne<UserAccount>().WithMany().HasForeignKey(b => b.PublishedById).OnDelete(DeleteBehavior.Restrict);
            branding.Property(b => b.ClientId).IsRequired();
            branding.Property(b => b.Draft).HasColumnType("jsonb");
            branding.Property(b => b.Published).HasColumnType("jsonb");
            branding.Property(b => b.Version).IsRowVersion();
            branding.HasIndex(b => new { b.TenantId, b.ClientId }).IsUnique();
        });

        modelBuilder.Entity<Notifications.ClientNotificationTemplate>(template =>
        {
            template.ToTable("client_notification_templates");
            template.HasKey(t => t.Id);
            template.Property(t => t.Id).ValueGeneratedNever();
            template.HasOne<Tenant>().WithMany().HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Restrict);
            template.Property(t => t.ClientId).IsRequired();
            template.Property(t => t.EventType).HasMaxLength(Zelvo.Data.Notifications.Notification.EventTypeMaxLength);
            template.ConfigureLocalizedText(t => t.Subject, "subject", Zelvo.Data.Notifications.NotificationTemplate.SubjectMaxLength);
            template.ConfigureLocalizedText(t => t.Body, "body", Zelvo.Data.Notifications.NotificationTemplate.BodyMaxLength);
            template.ConfigureLocalizedText(t => t.InApp, "in_app", Zelvo.Data.Notifications.NotificationTemplate.InAppMaxLength);
            template.ConfigureLocalizedText(t => t.Action, "action", Zelvo.Data.Notifications.NotificationTemplate.ActionMaxLength);
            template.Property(t => t.Version).IsRowVersion();
            template.HasIndex(t => new { t.TenantId, t.ClientId, t.EventType }).IsUnique();
        });

        modelBuilder.Entity<ClientOrganisation>(client =>
        {
            client.ToTable("clients", table => table.HasCheckConstraint("ck_clients_key", "key ~ '^[a-z0-9]([a-z0-9-]{0,38}[a-z0-9])?$'"));
            client.HasKey(c => c.Id);
            client.Property(c => c.Id).ValueGeneratedNever();
            client.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
            client.Property(c => c.Key).HasMaxLength(ClientOrganisation.KeyMaxLength);
            client.ConfigureLocalizedText(c => c.Name, "name", ClientOrganisation.NameMaxLength);
            client.Property(c => c.Version).IsRowVersion();
            client.HasIndex(c => new { c.TenantId, c.Key }).IsUnique();
        });

        modelBuilder.Entity<ClientAccess>(access =>
        {
            access.ToTable("client_access", table =>
                table.HasCheckConstraint("ck_client_access_who", "num_nonnulls(user_id, group_id) = 1"));
            access.HasKey(a => a.Id);
            access.Property(a => a.Id).ValueGeneratedNever();
            access.HasOne<Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Restrict);
            access.HasOne<ClientOrganisation>().WithMany().HasForeignKey(a => a.ClientId).OnDelete(DeleteBehavior.Cascade);
            access.HasOne<UserAccount>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            access.HasOne<SupportGroup>().WithMany().HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Cascade);
            access.HasIndex(a => new { a.ClientId, a.UserId }).IsUnique().HasFilter("user_id IS NOT NULL");
            access.HasIndex(a => new { a.ClientId, a.GroupId }).IsUnique().HasFilter("group_id IS NOT NULL");
        });

        modelBuilder.Entity<Integrations.ApiClient>().Property(c => c.ClientAccess).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ClientAccessMode.Own);
        modelBuilder.Entity<Integrations.WebhookSubscription>().Property(c => c.ClientAccess).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ClientAccessMode.Own);
        modelBuilder.Entity<Channels.Mailbox>().HasOne<ClientOrganisation>().WithMany().HasForeignKey(m => m.ServedClientId).OnDelete(DeleteBehavior.Restrict);

        // Every client-owned record: the column, its index and its reference. A trigger fills the
        // client of a new row from its requester, parent or session when none is given, so the
        // value is read back after each insert.
        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(t => typeof(IClientOwned).IsAssignableFrom(t.ClrType)).ToList())
        {
            var entity = modelBuilder.Entity(type.ClrType);
            entity.Property(nameof(IClientOwned.ClientId)).HasDefaultValueSql("NULL").ValueGeneratedOnAdd();
            entity.HasOne(typeof(ClientOrganisation)).WithMany().HasForeignKey(nameof(IClientOwned.ClientId)).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
