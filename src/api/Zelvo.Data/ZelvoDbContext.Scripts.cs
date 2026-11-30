using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Apps;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Sandboxed server-side scripts (module 28, task X1).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Scripts.</summary>
    public DbSet<Script> Scripts => Set<Script>();

    /// <summary>Versions of scripts.</summary>
    public DbSet<ScriptVersion> ScriptVersions => Set<ScriptVersion>();

    /// <summary>Secrets of scripts.</summary>
    public DbSet<ScriptSecret> ScriptSecrets => Set<ScriptSecret>();

    /// <summary>Runs of scripts (kept 30 days).</summary>
    public DbSet<ScriptRun> ScriptRuns => Set<ScriptRun>();

    private static void ConfigureScripts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Script>(script =>
        {
            script.ToTable("scripts", table =>
            {
                table.HasCheckConstraint("ck_scripts_key", "key ~ '^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$'");
                table.HasCheckConstraint("ck_scripts_schedule_kind", EnumCheck("schedule_kind", Enum.GetNames<ScriptScheduleKind>()));
                table.HasCheckConstraint("ck_scripts_schedule_input", "jsonb_typeof(schedule_input) = 'object'");
                table.HasCheckConstraint("ck_scripts_schedule_every", "schedule_every IS NULL OR schedule_every BETWEEN 5 AND 1440");
                table.HasCheckConstraint("ck_scripts_schedule_time", "schedule_time IS NULL OR schedule_time ~ '^([01][0-9]|2[0-3]):[0-5][0-9]$'");
                table.HasCheckConstraint("ck_scripts_schedule_day", "schedule_day IS NULL OR schedule_day BETWEEN 1 AND 28");
            });
            script.HasKey(s => s.Id);
            script.Property(s => s.Id).ValueGeneratedNever();
            script.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            script.HasOne<ApiClient>().WithMany().HasForeignKey(s => s.ApiClientId).OnDelete(DeleteBehavior.Restrict);
            script.HasOne<ScriptVersion>().WithMany().HasForeignKey(s => s.CurrentVersionId).OnDelete(DeleteBehavior.NoAction);
            script.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.SystemUserId).OnDelete(DeleteBehavior.Restrict);
            script.HasOne<App>().WithMany().HasForeignKey(s => s.AppId).OnDelete(DeleteBehavior.SetNull);
            script.Property(s => s.Key).HasMaxLength(Script.KeyMaxLength);
            script.ConfigureLocalizedText(s => s.Name, "name", Script.NameMaxLength);
            script.ConfigureLocalizedText(s => s.Description, "description", Script.DescriptionMaxLength);
            script.Property(s => s.ScheduleKind).HasConversion<string>().HasMaxLength(20);
            script.Property(s => s.ScheduleTime).HasMaxLength(5);
            script.Property(s => s.ScheduleInput).HasColumnType("jsonb");
            script.Property(s => s.Version).IsRowVersion();
            script.HasIndex(s => new { s.TenantId, s.Key }).IsUnique();
            script.HasIndex(s => s.ApiClientId).IsUnique();
            script.HasIndex(s => new { s.TenantId, s.NextRunAt }).HasFilter("schedule_kind <> 'None'");
        });

        modelBuilder.Entity<ScriptVersion>(version =>
        {
            version.ToTable("script_versions", table =>
            {
                table.HasCheckConstraint("ck_script_versions_state", EnumCheck("state", Enum.GetNames<ScriptVersionState>()));
                table.HasCheckConstraint("ck_script_versions_source", EnumCheck("source", Enum.GetNames<ScriptVersionSource>()));
                table.HasCheckConstraint("ck_script_versions_inputs", "jsonb_typeof(inputs) = 'array'");
                table.HasCheckConstraint("ck_script_versions_outputs", "jsonb_typeof(outputs) = 'array'");
                table.HasCheckConstraint("ck_script_versions_timeout", "timeout_seconds BETWEEN 1 AND 30");
                table.HasCheckConstraint("ck_script_versions_code", "length(code) <= 204800");
                table.HasCheckConstraint("ck_script_versions_approved",
                    "(state IN ('Approved', 'Superseded')) = (approved_at IS NOT NULL)");
            });
            version.HasKey(v => v.Id);
            version.Property(v => v.Id).ValueGeneratedNever();
            version.HasOne<Tenant>().WithMany().HasForeignKey(v => v.TenantId).OnDelete(DeleteBehavior.Restrict);
            version.HasOne<Script>().WithMany().HasForeignKey(v => v.ScriptId).OnDelete(DeleteBehavior.Cascade);
            version.HasOne<Role>().WithMany().HasForeignKey(v => v.RoleId).OnDelete(DeleteBehavior.Restrict);
            version.Property(v => v.Inputs).HasColumnType("jsonb");
            version.Property(v => v.Outputs).HasColumnType("jsonb");
            version.Property(v => v.Hosts).HasColumnType("text[]").HasDefaultValueSql("'{}'");
            version.Property(v => v.Scopes).HasColumnType("text[]").HasDefaultValueSql("'{}'");
            version.Property(v => v.State).HasConversion<string>().HasMaxLength(20);
            version.Property(v => v.Source).HasConversion<string>().HasMaxLength(20);
            version.Property(v => v.Version).IsRowVersion();
            version.HasIndex(v => new { v.ScriptId, v.Number }).IsUnique();
            // One draft and one approved version per script at a time.
            version.HasIndex(v => v.ScriptId).IsUnique().HasFilter("state = 'Draft'").HasDatabaseName("ix_script_versions_one_draft");
            version.HasIndex(v => v.ScriptId).IsUnique().HasFilter("state = 'Approved'").HasDatabaseName("ix_script_versions_one_approved");
            version.HasIndex(v => v.TenantId);
            version.HasIndex(v => v.RoleId);
        });

        modelBuilder.Entity<ScriptSecret>(secret =>
        {
            secret.ToTable("script_secrets", table => table.HasCheckConstraint("ck_script_secrets_name", "name ~ '^[A-Za-z][A-Za-z0-9_]{0,63}$'"));
            secret.HasKey(s => s.Id);
            secret.Property(s => s.Id).ValueGeneratedNever();
            secret.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            secret.HasOne<Script>().WithMany().HasForeignKey(s => s.ScriptId).OnDelete(DeleteBehavior.Cascade);
            secret.Property(s => s.Name).HasMaxLength(ScriptSecret.NameMaxLength);
            secret.HasIndex(s => new { s.ScriptId, s.Name }).IsUnique();
            secret.HasIndex(s => s.TenantId);
        });

        modelBuilder.Entity<ScriptRun>(run =>
        {
            run.ToTable("script_runs", table =>
            {
                table.HasCheckConstraint("ck_script_runs_trigger", EnumCheck("trigger", Enum.GetNames<ScriptRunTrigger>()));
                table.HasCheckConstraint("ck_script_runs_status", EnumCheck("status", Enum.GetNames<ScriptRunStatus>()));
                table.HasCheckConstraint("ck_script_runs_input", "jsonb_typeof(input) = 'object'");
                table.HasCheckConstraint("ck_script_runs_log", "jsonb_typeof(log) = 'array'");
                table.HasCheckConstraint("ck_script_runs_token_prefix", "token_prefix ~ '^[a-z0-9]{12}$'");
            });
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
            run.HasOne<Script>().WithMany().HasForeignKey(r => r.ScriptId).OnDelete(DeleteBehavior.Cascade);
            run.HasOne<ScriptVersion>().WithMany().HasForeignKey(r => r.VersionId).OnDelete(DeleteBehavior.SetNull);
            run.HasOne<Ticket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.SetNull);
            run.Property(r => r.Trigger).HasConversion<string>().HasMaxLength(20);
            run.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            run.Property(r => r.Code).HasMaxLength(40);
            run.Property(r => r.Error).HasMaxLength(ScriptRun.ErrorMaxLength);
            run.Property(r => r.Input).HasColumnType("jsonb");
            run.Property(r => r.Output).HasColumnType("jsonb");
            run.Property(r => r.Log).HasColumnType("jsonb");
            run.Property(r => r.Action).HasColumnType("jsonb");
            run.Property(r => r.TokenPrefix).HasMaxLength(ScriptRun.TokenPrefixLength);
            run.HasIndex(r => new { r.TenantId, r.TokenPrefix }).IsUnique().HasFilter("token_prefix IS NOT NULL");
            run.HasIndex(r => new { r.TenantId, r.ScriptId, r.CreatedAt });
            run.HasIndex(r => new { r.TenantId, r.Status, r.NextAttemptAt });
            run.HasIndex(r => new { r.TenantId, r.StartedAt });
            run.HasIndex(r => r.TicketId);
            run.HasIndex(r => r.VersionId);
        });
    }
}
