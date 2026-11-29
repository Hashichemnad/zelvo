using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Directory;
using Zelvo.Data.Identity;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Continual improvement (module 25, task P2): customer voice themes and the improvement register.</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Themes of complaints and suggestions.</summary>
    public DbSet<VoiceTheme> VoiceThemes => Set<VoiceTheme>();

    /// <summary>Complaints and suggestions in themes.</summary>
    public DbSet<VoiceThemeRecord> VoiceThemeRecords => Set<VoiceThemeRecord>();

    /// <summary>The continual improvement register.</summary>
    public DbSet<ImprovementItem> ImprovementItems => Set<ImprovementItem>();

    /// <summary>Tickets linked to improvement items.</summary>
    public DbSet<ImprovementItemTicket> ImprovementItemTickets => Set<ImprovementItemTicket>();

    /// <summary>Last improvement item number per tenant.</summary>
    public DbSet<ImprovementNumberSequence> ImprovementNumberSequences => Set<ImprovementNumberSequence>();


    private static void ConfigureImprovement(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VoiceTheme>(theme =>
        {
            theme.ToTable("voice_themes", table =>
            {
                table.HasCheckConstraint("ck_voice_themes_status", EnumCheck("status", Enum.GetNames<VoiceThemeStatus>()));
                table.HasCheckConstraint("ck_voice_themes_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                table.HasCheckConstraint("ck_voice_themes_confidence", "confidence IS NULL OR confidence BETWEEN 0 AND 100");
                table.HasCheckConstraint("ck_voice_themes_count", "record_count >= 0");
                table.HasCheckConstraint("ck_voice_themes_merged", "(status = 'Merged') = (merged_into_id IS NOT NULL)");
                table.HasCheckConstraint("ck_voice_themes_dismissed", "status <> 'Dismissed' OR length(btrim(dismiss_reason)) > 0");
            });
            theme.HasKey(t => t.Id);
            theme.Property(t => t.Id).ValueGeneratedNever();
            theme.HasOne<Tenant>().WithMany().HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Restrict);
            theme.HasOne<VoiceTheme>().WithMany().HasForeignKey(t => t.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
            theme.HasOne<UserAccount>().WithMany().HasForeignKey(t => t.EditedById).OnDelete(DeleteBehavior.SetNull);
            theme.HasOne<UserAccount>().WithMany().HasForeignKey(t => t.DecidedById).OnDelete(DeleteBehavior.SetNull);
            theme.ConfigureLocalizedText(t => t.Title, "title", VoiceTheme.TitleMaxLength);
            theme.ConfigureLocalizedText(t => t.Description, "description", VoiceTheme.TextMaxLength);
            theme.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            theme.Property(t => t.DismissReason).HasMaxLength(VoiceTheme.TextMaxLength);
            theme.Property(t => t.Version).IsRowVersion();
            theme.HasIndex(t => new { t.TenantId, t.Status, t.RecordCount });
        });

        modelBuilder.Entity<VoiceThemeRecord>(record =>
        {
            record.ToTable("voice_theme_records");
            record.HasKey(r => new { r.ThemeId, r.TicketId });
            record.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            record.HasOne<VoiceTheme>().WithMany().HasForeignKey(r => r.ThemeId).OnDelete(DeleteBehavior.Cascade);
            record.HasOne<Ticket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.Cascade);

            // A record is in one theme at most.
            record.HasIndex(r => new { r.TenantId, r.TicketId }).IsUnique();
        });

        modelBuilder.Entity<ImprovementItem>(item =>
        {
            item.ToTable("improvement_items", table =>
            {
                table.HasCheckConstraint("ck_improvement_items_status", EnumCheck("status", Enum.GetNames<ImprovementStatus>()));
                table.HasCheckConstraint("ck_improvement_items_source", EnumCheck("source", Enum.GetNames<ImprovementSource>()));
                table.HasCheckConstraint("ck_improvement_items_sequence", "sequence >= 1");
                table.HasCheckConstraint("ck_improvement_items_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                table.HasCheckConstraint("ck_improvement_items_rejected", "status <> 'Rejected' OR length(btrim(rejection_reason)) > 0");
                table.HasCheckConstraint("ck_improvement_items_done", "(status = 'Done') = (completed_at IS NOT NULL)");
            });
            item.HasKey(i => i.Id);
            item.Property(i => i.Id).ValueGeneratedNever();
            item.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);
            item.HasOne<VoiceTheme>().WithMany().HasForeignKey(i => i.ThemeId).OnDelete(DeleteBehavior.SetNull);
            item.HasOne<UserAccount>().WithMany().HasForeignKey(i => i.OwnerId).OnDelete(DeleteBehavior.SetNull);
            item.HasOne<SupportGroup>().WithMany().HasForeignKey(i => i.OwnerGroupId).OnDelete(DeleteBehavior.SetNull);
            item.HasOne<UserAccount>().WithMany().HasForeignKey(i => i.CreatedById).OnDelete(DeleteBehavior.SetNull);
            item.Property(i => i.Number).HasMaxLength(ImprovementItem.NumberMaxLength);
            item.ConfigureLocalizedText(i => i.Title, "title", ImprovementItem.TitleMaxLength);
            item.ConfigureLocalizedText(i => i.Description, "description", ImprovementItem.DescriptionMaxLength);
            item.ConfigureLocalizedText(i => i.BenefitExpected, "benefit_expected", ImprovementItem.TextMaxLength);
            item.ConfigureLocalizedText(i => i.BenefitAchieved, "benefit_achieved", ImprovementItem.TextMaxLength);
            item.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.Source).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.RejectionReason).HasMaxLength(ImprovementItem.TextMaxLength);
            item.Property(i => i.Version).IsRowVersion();
            item.HasIndex(i => new { i.TenantId, i.Number }).IsUnique();
            item.HasIndex(i => new { i.TenantId, i.Sequence }).IsUnique();
            item.HasIndex(i => new { i.TenantId, i.Status, i.TargetDate });
            item.HasIndex(i => i.ThemeId);
        });

        modelBuilder.Entity<ImprovementItemTicket>(link =>
        {
            link.ToTable("improvement_item_tickets");
            link.HasKey(l => new { l.ItemId, l.TicketId });
            link.HasOne<Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
            link.HasOne<ImprovementItem>().WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<Ticket>().WithMany().HasForeignKey(l => l.TicketId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<UserAccount>().WithMany().HasForeignKey(l => l.LinkedById).OnDelete(DeleteBehavior.SetNull);
            link.HasIndex(l => new { l.TenantId, l.TicketId });
        });

        modelBuilder.Entity<ImprovementNumberSequence>(sequence =>
        {
            sequence.ToTable("improvement_number_sequences");
            sequence.HasKey(s => s.TenantId);
            sequence.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
