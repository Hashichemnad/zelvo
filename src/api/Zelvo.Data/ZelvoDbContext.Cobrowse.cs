using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Channels;
using Zelvo.Data.Cobrowse;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data;

/// <summary>Co-browse of the portal (module 31, task S2).</summary>
public sealed partial class ZelvoDbContext
{
    /// <summary>Co-browse sessions.</summary>
    public DbSet<CobrowseSession> CobrowseSessions => Set<CobrowseSession>();

    /// <summary>Relayed batches of running co-browse sessions.</summary>
    public DbSet<CobrowseEvent> CobrowseEvents => Set<CobrowseEvent>();

    private static void ConfigureCobrowse(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CobrowseSession>(session =>
        {
            session.ToTable("cobrowse_sessions", table =>
            {
                table.HasCheckConstraint("ck_cobrowse_sessions_state", EnumCheck("state", Enum.GetNames<CobrowseState>()));
                table.HasCheckConstraint("ck_cobrowse_sessions_control", EnumCheck("control", Enum.GetNames<CobrowseControl>()));
                table.HasCheckConstraint("ck_cobrowse_sessions_end_reason", "end_reason IS NULL OR " + EnumCheck("end_reason", Enum.GetNames<CobrowseEndReason>()));
                table.HasCheckConstraint("ck_cobrowse_sessions_ended", "(state = 'Ended') = (ended_at IS NOT NULL AND end_reason IS NOT NULL)");
                table.HasCheckConstraint("ck_cobrowse_sessions_agent", "state = 'WaitingForAgent' OR state = 'Ended' OR agent_id IS NOT NULL");
                table.HasCheckConstraint("ck_cobrowse_sessions_code", "state <> 'WaitingForAgent' OR code_hash IS NOT NULL");
                table.HasCheckConstraint("ck_cobrowse_sessions_control_active", "control = 'None' OR state = 'Active'");
            });
            session.HasKey(s => s.Id);
            session.Property(s => s.Id).ValueGeneratedNever();
            session.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);
            session.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.RequesterId).OnDelete(DeleteBehavior.Cascade);
            session.HasOne<UserAccount>().WithMany().HasForeignKey(s => s.AgentId).OnDelete(DeleteBehavior.SetNull);
            session.HasOne<Ticket>().WithMany().HasForeignKey(s => s.TicketId).OnDelete(DeleteBehavior.SetNull);
            session.HasOne<ChatSession>().WithMany().HasForeignKey(s => s.ChatSessionId).OnDelete(DeleteBehavior.SetNull);
            session.Property(s => s.State).HasConversion<string>().HasMaxLength(20);
            session.Property(s => s.Control).HasConversion<string>().HasMaxLength(20);
            session.Property(s => s.EndReason).HasConversion<string>().HasMaxLength(20);
            session.Property(s => s.CodeHash).HasMaxLength(64);
            session.Property(s => s.AgentNote).HasMaxLength(CobrowseSession.NoteMaxLength);
            session.Property(s => s.Version).IsRowVersion();
            // A waiting code is unique while it waits.
            session.HasIndex(s => new { s.TenantId, s.CodeHash }).IsUnique().HasFilter("state = 'WaitingForAgent'");
            session.HasIndex(s => new { s.TenantId, s.State });
            session.HasIndex(s => s.RequesterId);
            session.HasIndex(s => s.AgentId);
            session.HasIndex(s => s.TicketId);
            session.HasIndex(s => s.ChatSessionId);
        });

        modelBuilder.Entity<CobrowseEvent>(e =>
        {
            e.ToTable("cobrowse_events", table =>
            {
                table.HasCheckConstraint("ck_cobrowse_events_direction", EnumCheck("direction", Enum.GetNames<CobrowseDirection>()));
                table.HasCheckConstraint("ck_cobrowse_events_payload", $"length(payload) <= {CobrowseEvent.PayloadMaxLength}");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CobrowseSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Direction).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.SessionId, x.Sequence }).IsUnique();
        });
    }
}
