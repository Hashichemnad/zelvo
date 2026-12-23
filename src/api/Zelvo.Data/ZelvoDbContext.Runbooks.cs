using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Changes;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Self-healing runbooks (module 29, task R1).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Runbooks.</summary>
    public DbSet<Runbook> Runbooks => Set<Runbook>();

    /// <summary>Versions of runbooks.</summary>
    public DbSet<RunbookVersion> RunbookVersions => Set<RunbookVersion>();

    /// <summary>Runs of runbooks.</summary>
    public DbSet<RunbookRun> RunbookRuns => Set<RunbookRun>();

    /// <summary>Steps of runs.</summary>
    public DbSet<RunbookRunStep> RunbookRunSteps => Set<RunbookRunStep>();

    /// <summary>The last runbook number per tenant.</summary>
    public DbSet<RunbookNumberSequence> RunbookNumberSequences => Set<RunbookNumberSequence>();

    /// <summary>What may start a runbook (task R2), waiting for the runbook job.</summary>
    public DbSet<RunbookSignalEntry> RunbookSignals => Set<RunbookSignalEntry>();

    /// <summary>The AI's choices of approved runbooks (task R2).</summary>
    public DbSet<RunbookSuggestion> RunbookSuggestions => Set<RunbookSuggestion>();

    private static void ConfigureRunbooks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Runbook>(runbook =>
        {
            runbook.ToTable("runbooks", table => table.HasCheckConstraint("ck_runbooks_key", "key ~ '^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$'"));
            runbook.HasKey(r => r.Id);
            runbook.Property(r => r.Id).ValueGeneratedNever();
            runbook.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            runbook.HasOne<RunbookVersion>().WithMany().HasForeignKey(r => r.CurrentVersionId).OnDelete(DeleteBehavior.NoAction);
            runbook.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.SystemUserId).OnDelete(DeleteBehavior.Restrict);
            runbook.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.AutomaticPausedById).OnDelete(DeleteBehavior.SetNull);
            runbook.Property(r => r.Number).HasMaxLength(Runbook.NumberMaxLength);
            runbook.Property(r => r.Key).HasMaxLength(Runbook.KeyMaxLength);
            runbook.ConfigureLocalizedText(r => r.Name, "name", Runbook.NameMaxLength);
            runbook.ConfigureLocalizedText(r => r.Description, "description", Runbook.DescriptionMaxLength);
            runbook.Property(r => r.Version).IsRowVersion();
            runbook.HasIndex(r => new { r.TenantId, r.Key }).IsUnique();
            runbook.HasIndex(r => new { r.TenantId, r.Sequence }).IsUnique();
        });

        modelBuilder.Entity<RunbookNumberSequence>(sequence =>
        {
            sequence.ToTable("runbook_number_sequences");
            sequence.HasKey(s => s.TenantId);
            sequence.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RunbookVersion>(version =>
        {
            version.ToTable("runbook_versions", table =>
            {
                table.HasCheckConstraint("ck_runbook_versions_state", EnumCheck("state", Enum.GetNames<RunbookVersionState>()));
                table.HasCheckConstraint("ck_runbook_versions_source", EnumCheck("source", Enum.GetNames<RunbookVersionSource>()));
                table.HasCheckConstraint("ck_runbook_versions_proposed_risk", EnumCheck("proposed_risk", Enum.GetNames<RunbookRisk>()));
                table.HasCheckConstraint("ck_runbook_versions_risk", "risk IS NULL OR " + EnumCheck("risk", Enum.GetNames<RunbookRisk>()));
                table.HasCheckConstraint("ck_runbook_versions_inputs", "jsonb_typeof(inputs) = 'array'");
                table.HasCheckConstraint("ck_runbook_versions_steps", "jsonb_typeof(steps) = 'array'");
                table.HasCheckConstraint("ck_runbook_versions_automatic", "jsonb_typeof(automatic) = 'object'");
                // A version that ran or runs was approved, with its risk level.
                table.HasCheckConstraint("ck_runbook_versions_approved",
                    "(state IN ('Approved', 'Superseded')) = (approved_at IS NOT NULL AND risk IS NOT NULL)");
            });
            version.HasKey(v => v.Id);
            version.Property(v => v.Id).ValueGeneratedNever();
            version.HasOne<Tenant>().WithMany().HasForeignKey(v => v.TenantId).OnDelete(DeleteBehavior.Restrict);
            version.HasOne<Runbook>().WithMany().HasForeignKey(v => v.RunbookId).OnDelete(DeleteBehavior.Cascade);
            version.HasOne<ChangeTemplate>().WithMany().HasForeignKey(v => v.ChangeTemplateId).OnDelete(DeleteBehavior.SetNull);
            version.Property(v => v.State).HasConversion<string>().HasMaxLength(20);
            version.Property(v => v.Source).HasConversion<string>().HasMaxLength(20);
            version.Property(v => v.ProposedRisk).HasConversion<string>().HasMaxLength(10);
            version.Property(v => v.Risk).HasConversion<string>().HasMaxLength(10);
            version.Property(v => v.ClassIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'");
            version.Property(v => v.ItemIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'");
            version.Property(v => v.GroupIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'");
            version.Property(v => v.Inputs).HasColumnType("jsonb");
            version.Property(v => v.Steps).HasColumnType("jsonb");
            version.Property(v => v.Automatic).HasColumnType("jsonb").HasDefaultValueSql("'{}'");
            version.Property(v => v.ContentHash).HasMaxLength(64);
            version.Property(v => v.Version).IsRowVersion();
            version.HasIndex(v => new { v.RunbookId, v.Number }).IsUnique();
            // One draft and one approved version per runbook at a time.
            version.HasIndex(v => v.RunbookId).IsUnique().HasFilter("state = 'Draft'").HasDatabaseName("ix_runbook_versions_one_draft");
            version.HasIndex(v => v.RunbookId, "ix_runbook_versions_one_approved").IsUnique().HasFilter("state = 'Approved'");
            version.HasIndex(v => v.TenantId);
            version.HasIndex(v => v.ChangeTemplateId);
        });

        modelBuilder.Entity<RunbookRun>(run =>
        {
            run.ToTable("runbook_runs", table =>
            {
                table.HasCheckConstraint("ck_runbook_runs_trigger", EnumCheck("trigger", Enum.GetNames<RunbookTrigger>()));
                table.HasCheckConstraint("ck_runbook_runs_status", EnumCheck("status", Enum.GetNames<RunbookRunStatus>()));
                table.HasCheckConstraint("ck_runbook_runs_input", "jsonb_typeof(input) = 'object'");
                // What later steps need (unmasked) never outlives the run.
                table.HasCheckConstraint("ck_runbook_runs_working", "finished_at IS NULL OR working IS NULL");
                table.HasCheckConstraint("ck_runbook_runs_finished",
                    "(status IN ('Succeeded', 'Failed', 'RolledBack', 'Stopped', 'Rejected', 'Expired')) = (finished_at IS NOT NULL)");
            });
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            run.HasOne<Runbook>().WithMany().HasForeignKey(r => r.RunbookId).OnDelete(DeleteBehavior.Cascade);
            run.HasOne<RunbookVersion>().WithMany().HasForeignKey(r => r.VersionId).OnDelete(DeleteBehavior.Cascade);
            run.HasOne<Ticket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<Ticket>().WithMany().HasForeignKey(r => r.ChangeId).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<AlertGroup>().WithMany().HasForeignKey(r => r.AlertGroupId).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<ConfigurationItem>().WithMany().HasForeignKey(r => r.ConfigurationItemId).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<UserAccount>().WithMany().HasForeignKey(r => r.RequestedById).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<RunbookRun>().WithMany().HasForeignKey(r => r.PreviewRunId).OnDelete(DeleteBehavior.SetNull);
            run.Property(r => r.Number).HasMaxLength(RunbookRun.NumberMaxLength);
            run.Property(r => r.Trigger).HasConversion<string>().HasMaxLength(20);
            run.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            run.Property(r => r.Input).HasColumnType("jsonb");
            run.Property(r => r.Working).HasColumnType("jsonb");
            run.Property(r => r.ContentHash).HasMaxLength(64);
            run.Property(r => r.Code).HasMaxLength(RunbookRun.CodeMaxLength);
            run.Property(r => r.Error).HasMaxLength(RunbookRun.ErrorMaxLength);
            run.HasIndex(r => new { r.TenantId, r.Number }).IsUnique();
            run.HasIndex(r => new { r.TenantId, r.CreatedAt });
            run.HasIndex(r => new { r.TenantId, r.NextAttemptAt }).HasFilter("next_attempt_at IS NOT NULL");
            run.HasIndex(r => new { r.RunbookId, r.CreatedAt });
            run.HasIndex(r => r.VersionId);
            run.HasIndex(r => r.PreviewRunId);
            run.HasIndex(r => r.TicketId);
            run.HasIndex(r => r.ChangeId);
            run.HasIndex(r => r.AlertGroupId);
            run.HasIndex(r => new { r.ConfigurationItemId, r.CreatedAt });
            run.HasIndex(r => r.RequestedById);
        });

        modelBuilder.Entity<RunbookRunStep>(step =>
        {
            step.ToTable("runbook_run_steps", table =>
            {
                table.HasCheckConstraint("ck_runbook_run_steps_phase", EnumCheck("phase", Enum.GetNames<RunbookPhase>()));
                table.HasCheckConstraint("ck_runbook_run_steps_status", EnumCheck("status", Enum.GetNames<RunbookStepStatus>()));
            });
            step.HasKey(s => s.Id);
            step.Property(s => s.Id).ValueGeneratedNever();
            step.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            step.HasOne<RunbookRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
            step.HasOne<ScriptRun>().WithMany().HasForeignKey(s => s.ScriptRunId).OnDelete(DeleteBehavior.SetNull);
            step.Property(s => s.Phase).HasConversion<string>().HasMaxLength(10);
            step.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
            step.Property(s => s.StepKey).HasMaxLength(RunbookRunStep.KeyMaxLength);
            step.Property(s => s.Request).HasMaxLength(RunbookRunStep.RequestMaxLength);
            step.Property(s => s.Output).HasColumnType("jsonb");
            step.Property(s => s.ExternalReference).HasMaxLength(RunbookRunStep.ReferenceMaxLength);
            step.Property(s => s.Code).HasMaxLength(RunbookRun.CodeMaxLength);
            step.Property(s => s.Error).HasMaxLength(RunbookRun.ErrorMaxLength);
            step.HasIndex(s => new { s.RunId, s.Phase, s.Position }).IsUnique();
            step.HasIndex(s => s.TenantId);
            step.HasIndex(s => s.ScriptRunId);
        });

        // Task R2: automatic runs.
        modelBuilder.Entity<RunbookSignalEntry>(signal =>
        {
            signal.ToTable("runbook_signals", table => table.HasCheckConstraint("ck_runbook_signals_kind", EnumCheck("kind", Enum.GetNames<RunbookSignalKind>())));
            signal.HasKey(s => s.Id);
            signal.Property(s => s.Id).ValueGeneratedNever();
            signal.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            signal.HasOne<AlertGroup>().WithMany().HasForeignKey(s => s.AlertGroupId).OnDelete(DeleteBehavior.Cascade);
            signal.HasOne<Ticket>().WithMany().HasForeignKey(s => s.TicketId).OnDelete(DeleteBehavior.Cascade);
            signal.HasOne<Runbook>().WithMany().HasForeignKey(s => s.RunbookId).OnDelete(DeleteBehavior.Cascade);
            signal.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            signal.HasIndex(s => new { s.TenantId, s.DueAt });
            signal.HasIndex(s => s.AlertGroupId);
            signal.HasIndex(s => s.TicketId);
            signal.HasIndex(s => s.RunbookId);
        });

        modelBuilder.Entity<RunbookSuggestion>(suggestion =>
        {
            suggestion.ToTable("runbook_suggestions", table =>
            {
                table.HasCheckConstraint("ck_runbook_suggestions_state", EnumCheck("state", Enum.GetNames<RunbookSuggestionState>()));
                table.HasCheckConstraint("ck_runbook_suggestions_inputs", "jsonb_typeof(inputs) = 'object'");
                table.HasCheckConstraint("ck_runbook_suggestions_confidence", "confidence BETWEEN 0 AND 100");
                table.HasCheckConstraint("ck_runbook_suggestions_subject", "ticket_id IS NOT NULL OR alert_group_id IS NOT NULL");
            });
            suggestion.HasKey(s => s.Id);
            suggestion.Property(s => s.Id).ValueGeneratedNever();
            suggestion.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            suggestion.HasOne<Runbook>().WithMany().HasForeignKey(s => s.RunbookId).OnDelete(DeleteBehavior.Cascade);
            suggestion.HasOne<RunbookVersion>().WithMany().HasForeignKey(s => s.VersionId).OnDelete(DeleteBehavior.Cascade);
            suggestion.HasOne<Ticket>().WithMany().HasForeignKey(s => s.TicketId).OnDelete(DeleteBehavior.Cascade);
            suggestion.HasOne<AlertGroup>().WithMany().HasForeignKey(s => s.AlertGroupId).OnDelete(DeleteBehavior.Cascade);
            suggestion.HasOne<RunbookRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.SetNull);
            suggestion.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.DecidedById).OnDelete(DeleteBehavior.SetNull);
            suggestion.Property(s => s.Inputs).HasColumnType("jsonb");
            suggestion.Property(s => s.Reason).HasMaxLength(RunbookSuggestion.ReasonMaxLength);
            suggestion.Property(s => s.State).HasConversion<string>().HasMaxLength(20);
            suggestion.HasIndex(s => s.TenantId);
            suggestion.HasIndex(s => s.RunbookId);
            suggestion.HasIndex(s => s.VersionId);
            suggestion.HasIndex(s => s.TicketId);
            suggestion.HasIndex(s => s.AlertGroupId);
            suggestion.HasIndex(s => s.RunId);
            suggestion.HasIndex(s => s.DecidedById);
        });
    }
}
