using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Directory;
using Zelvo.Data.Identity;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Post-incident reviews (module 24, task P1).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Post-incident reviews.</summary>
    public DbSet<IncidentReview> IncidentReviews => Set<IncidentReview>();

    /// <summary>Action items of reviews.</summary>
    public DbSet<ReviewAction> ReviewActions => Set<ReviewAction>();

    /// <summary>Last review number per tenant.</summary>
    public DbSet<ReviewNumberSequence> ReviewNumberSequences => Set<ReviewNumberSequence>();

    private static void ConfigureReviews(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IncidentReview>(review =>
        {
            review.ToTable("incident_reviews", table =>
            {
                table.HasCheckConstraint("ck_incident_reviews_status", EnumCheck("status", Enum.GetNames<ReviewStatus>()));
                table.HasCheckConstraint("ck_incident_reviews_language", "language IN ('en', 'ar')");
                table.HasCheckConstraint("ck_incident_reviews_sequence", "sequence >= 1");
                table.HasCheckConstraint("ck_incident_reviews_timeline", "jsonb_typeof(timeline) = 'array'");
                table.HasCheckConstraint("ck_incident_reviews_impact_facts", "jsonb_typeof(impact_facts) = 'object'");
                table.HasCheckConstraint("ck_incident_reviews_sources", "jsonb_typeof(sources) = 'object'");
                table.HasCheckConstraint("ck_incident_reviews_approved", "(status = 'Approved') = (approved_at IS NOT NULL)");
            });
            review.HasKey(r => r.Id);
            review.Property(r => r.Id).ValueGeneratedNever();
            review.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            review.HasOne<Ticket>().WithMany().HasForeignKey(r => r.IncidentId).OnDelete(DeleteBehavior.Cascade);
            review.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.CreatedById).OnDelete(DeleteBehavior.SetNull);
            review.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.SubmittedById).OnDelete(DeleteBehavior.SetNull);
            review.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.ApprovedById).OnDelete(DeleteBehavior.SetNull);
            review.Property(r => r.Number).HasMaxLength(IncidentReview.NumberMaxLength);
            review.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            review.Property(r => r.Language).HasMaxLength(2);
            review.ConfigureLocalizedText(r => r.Title, "title", IncidentReview.TitleMaxLength);
            review.ConfigureLocalizedText(r => r.Summary, "summary", IncidentReview.TextMaxLength);
            review.ConfigureLocalizedText(r => r.Impact, "impact", IncidentReview.TextMaxLength);
            review.ConfigureLocalizedText(r => r.RootCause, "root_cause", IncidentReview.TextMaxLength);
            review.ConfigureLocalizedText(r => r.Lessons, "lessons", IncidentReview.TextMaxLength);
            review.Property(r => r.Timeline).HasColumnType("jsonb");
            review.Property(r => r.ImpactFacts).HasColumnType("jsonb");
            review.Property(r => r.Sources).HasColumnType("jsonb");
            review.Property(r => r.DraftedLanguages).HasMaxLength(5);
            review.Property(r => r.ReturnReason).HasMaxLength(IncidentReview.ReasonMaxLength);
            review.Property(r => r.Version).IsRowVersion();
            review.HasIndex(r => new { r.TenantId, r.Number }).IsUnique();
            review.HasIndex(r => new { r.TenantId, r.Sequence }).IsUnique();
            // One review per incident.
            review.HasIndex(r => r.IncidentId).IsUnique();
            review.HasIndex(r => new { r.TenantId, r.Status });
            review.HasIndex(r => r.CreatedById);
            review.HasIndex(r => r.SubmittedById);
            review.HasIndex(r => r.ApprovedById);
        });

        modelBuilder.Entity<ReviewAction>(action =>
        {
            action.ToTable("review_actions", table =>
            {
                table.HasCheckConstraint("ck_review_actions_kind", EnumCheck("kind", Enum.GetNames<ReviewActionKind>()));
                table.HasCheckConstraint("ck_review_actions_state", EnumCheck("state", Enum.GetNames<ReviewActionState>()));
                table.HasCheckConstraint("ck_review_actions_title", "coalesce(length(btrim(title_en)), 0) + coalesce(length(btrim(title_ar)), 0) > 0");
                table.HasCheckConstraint("ck_review_actions_sources", "jsonb_typeof(sources) = 'array'");
                table.HasCheckConstraint("ck_review_actions_raised",
                    "state <> 'Raised' OR task_id IS NOT NULL OR ticket_id IS NOT NULL OR improvement_item_id IS NOT NULL");
            });
            action.HasKey(a => a.Id);
            action.Property(a => a.Id).ValueGeneratedNever();
            action.HasOne<Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Restrict);
            action.HasOne<IncidentReview>().WithMany().HasForeignKey(a => a.ReviewId).OnDelete(DeleteBehavior.Cascade);
            action.HasOne<SupportGroup>().WithMany().HasForeignKey(a => a.OwnerGroupId).OnDelete(DeleteBehavior.SetNull);
            action.HasOne<UserAccount>().WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.SetNull);
            action.HasOne<UserAccount>().WithMany().HasForeignKey(a => a.DecidedById).OnDelete(DeleteBehavior.SetNull);
            action.HasOne<Catalog.RequestTask>().WithMany().HasForeignKey(a => a.TaskId).OnDelete(DeleteBehavior.SetNull);
            action.HasOne<Ticket>().WithMany().HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.SetNull);
            action.HasOne<ImprovementItem>().WithMany().HasForeignKey(a => a.ImprovementItemId).OnDelete(DeleteBehavior.SetNull);
            action.ConfigureLocalizedText(a => a.Title, "title", ReviewAction.TitleMaxLength);
            action.ConfigureLocalizedText(a => a.Description, "description", ReviewAction.DescriptionMaxLength);
            action.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
            action.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
            action.Property(a => a.Sources).HasColumnType("jsonb");
            action.Property(a => a.Version).IsRowVersion();
            action.HasIndex(a => new { a.ReviewId, a.Position });
            action.HasIndex(a => a.OwnerGroupId);
            action.HasIndex(a => a.OwnerId);
            action.HasIndex(a => a.DecidedById);
            action.HasIndex(a => a.TaskId);
            action.HasIndex(a => a.TicketId);
            action.HasIndex(a => a.ImprovementItemId);
        });

        modelBuilder.Entity<ReviewNumberSequence>(sequence =>
        {
            sequence.ToTable("review_number_sequences");
            sequence.HasKey(s => s.TenantId);
            sequence.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
