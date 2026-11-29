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

    /// <summary>Experience surveys (task P3).</summary>
    public DbSet<Survey> Surveys => Set<Survey>();

    /// <summary>Invitations to answer surveys.</summary>
    public DbSet<SurveyInvitation> SurveyInvitations => Set<SurveyInvitation>();

    /// <summary>Answers to surveys.</summary>
    public DbSet<SurveyResponse> SurveyResponses => Set<SurveyResponse>();

    /// <summary>Experience targets (XLAs).</summary>
    public DbSet<ExperienceTarget> ExperienceTargets => Set<ExperienceTarget>();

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

        // Task P3: surveys and experience targets.
        modelBuilder.Entity<Survey>(survey =>
        {
            survey.ToTable("surveys", table =>
            {
                table.HasCheckConstraint("ck_surveys_trigger", EnumCheck("trigger", Enum.GetNames<SurveyTrigger>()));
                table.HasCheckConstraint("ck_surveys_frequency", EnumCheck("frequency", Enum.GetNames<SurveyFrequency>()));
                table.HasCheckConstraint("ck_surveys_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
                table.HasCheckConstraint("ck_surveys_sample", "sample_percent BETWEEN 1 AND 100");
                table.HasCheckConstraint("ck_surveys_interval", "interval BETWEEN 1 AND 12");
                table.HasCheckConstraint("ck_surveys_expiry", "expiry_days BETWEEN 1 AND 60");
                table.HasCheckConstraint("ck_surveys_follow_up", "follow_up_below IS NULL OR follow_up_below BETWEEN 0 AND 10");
                table.HasCheckConstraint("ck_surveys_filters", "jsonb_typeof(filters) = 'object' AND jsonb_typeof(audience) = 'object'");
            });
            survey.HasKey(x => x.Id);
            survey.Property(x => x.Id).ValueGeneratedNever();
            survey.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            survey.HasOne<Forms.Form>().WithMany().HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Restrict);
            survey.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull);
            survey.ConfigureLocalizedText(x => x.Name, "name", Survey.NameMaxLength);
            survey.ConfigureLocalizedText(x => x.Intro, "intro", Survey.IntroMaxLength);
            survey.Property(x => x.Trigger).HasConversion<string>().HasMaxLength(20);
            survey.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(10);
            survey.Property(x => x.Filters).HasColumnType("jsonb");
            survey.Property(x => x.Audience).HasColumnType("jsonb");
            survey.Property(x => x.ScoreField).HasMaxLength(60);
            survey.Property(x => x.EffortField).HasMaxLength(60);
            survey.Property(x => x.Version).IsRowVersion();
            survey.HasIndex(x => new { x.TenantId, x.Active, x.Trigger });
            survey.HasIndex(x => x.FormId);
        });

        modelBuilder.Entity<SurveyInvitation>(invitation =>
        {
            invitation.ToTable("survey_invitations");
            invitation.HasKey(x => x.Id);
            invitation.Property(x => x.Id).ValueGeneratedNever();
            invitation.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            invitation.HasOne<Survey>().WithMany().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Cascade);
            invitation.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            invitation.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.SetNull);
            invitation.Property(x => x.Occurrence).HasMaxLength(SurveyInvitation.OccurrenceMaxLength);
            invitation.HasIndex(x => new { x.SurveyId, x.UserId, x.Occurrence }).IsUnique();
            invitation.HasIndex(x => new { x.TenantId, x.UserId, x.SentAt });
            invitation.HasIndex(x => x.TicketId);
        });

        modelBuilder.Entity<SurveyResponse>(response =>
        {
            response.ToTable("survey_responses", table =>
            {
                table.HasCheckConstraint("ck_survey_responses_score", "score IS NULL OR score BETWEEN 0 AND 10");
                table.HasCheckConstraint("ck_survey_responses_effort", "effort IS NULL OR effort BETWEEN 1 AND 5");
                table.HasCheckConstraint("ck_survey_responses_answers", "jsonb_typeof(answers) = 'object'");
                // Anonymous answers keep neither a person, nor an invitation, nor a ticket.
                table.HasCheckConstraint("ck_survey_responses_person", "(user_id IS NULL) = (invitation_id IS NULL)");
            });
            response.HasKey(x => x.Id);
            response.Property(x => x.Id).ValueGeneratedNever();
            response.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            response.HasOne<Survey>().WithMany().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Cascade);
            response.HasOne<Forms.FormVersion>().WithMany().HasForeignKey(x => x.FormVersionId).OnDelete(DeleteBehavior.Restrict);
            response.HasOne<SurveyInvitation>().WithMany().HasForeignKey(x => x.InvitationId).OnDelete(DeleteBehavior.SetNull);
            response.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            response.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.SetNull);
            response.HasOne<Ticket>().WithMany().HasForeignKey(x => x.FollowUpTicketId).OnDelete(DeleteBehavior.SetNull);
            response.HasOne<SupportGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.SetNull);
            response.Property(x => x.RecordType).HasConversion<string>().HasMaxLength(30);
            response.Property(x => x.Answers).HasColumnType("jsonb");
            response.HasIndex(x => new { x.TenantId, x.SurveyId, x.SubmittedAt });
            response.HasIndex(x => x.InvitationId).IsUnique();
            response.HasIndex(x => x.UserId);
            response.HasIndex(x => x.TicketId);
        });

        modelBuilder.Entity<ExperienceTarget>(target =>
        {
            target.ToTable("experience_targets", table =>
            {
                table.HasCheckConstraint("ck_experience_targets_metric", EnumCheck("metric", Enum.GetNames<ExperienceMetric>()));
                table.HasCheckConstraint("ck_experience_targets_period", EnumCheck("period", Enum.GetNames<ExperiencePeriod>()));
                table.HasCheckConstraint("ck_experience_targets_name", "coalesce(length(btrim(name_en)), 0) + coalesce(length(btrim(name_ar)), 0) > 0");
                table.HasCheckConstraint("ck_experience_targets_survey", "(metric IN ('SurveyScore', 'Effort')) = (survey_id IS NOT NULL)");
                table.HasCheckConstraint("ck_experience_targets_target", "target >= 0 AND target <= 100");
            });
            target.HasKey(x => x.Id);
            target.Property(x => x.Id).ValueGeneratedNever();
            target.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            target.HasOne<Survey>().WithMany().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Restrict);
            target.HasOne<Catalog.CatalogService>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.SetNull);
            target.ConfigureLocalizedText(x => x.Name, "name", Survey.NameMaxLength);
            target.Property(x => x.Metric).HasConversion<string>().HasMaxLength(20);
            target.Property(x => x.Period).HasConversion<string>().HasMaxLength(10);
            target.Property(x => x.RecordType).HasConversion<string>().HasMaxLength(30);
            target.Property(x => x.Target).HasPrecision(6, 2);
            target.Property(x => x.Version).IsRowVersion();
            target.HasIndex(x => new { x.TenantId, x.Active });
            target.HasIndex(x => x.SurveyId);
            target.HasIndex(x => x.ServiceId);
        });

        modelBuilder.Entity<ImprovementNumberSequence>(sequence =>
        {
            sequence.ToTable("improvement_number_sequences");
            sequence.HasKey(s => s.TenantId);
            sequence.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
