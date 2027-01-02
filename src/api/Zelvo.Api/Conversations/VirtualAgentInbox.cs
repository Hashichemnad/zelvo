using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Channels;
using Zelvo.Channels.Messaging;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Channels;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Tickets;

namespace Zelvo.Api.Conversations;

/// <summary>
/// Task V1: WhatsApp, SMS and Teams messages to channels with the virtual agent switched on. The
/// message goes into the person's conversation with the virtual agent (a <c>chat_sessions</c> row
/// of that channel), which <see cref="VirtualAgentJobs"/> answers in the background so the
/// provider's webhook is answered at once. Messages that start with the number of one of the
/// person's own tickets, and on WhatsApp and SMS messages while the person's ticket of the channel
/// is open, go to the ticket as before (E3). A voice note or file hands the conversation over: the
/// ticket is made and the file goes into it (with E3's transcription).
/// </summary>
internal sealed class VirtualAgentInbox(
    IServiceProvider services, ZelvoDbContext db, VirtualAgentConversations conversations, VirtualAgentSignal signal, TimeProvider time) : IVirtualAgentInbox
{
    public async Task<VirtualAgentTake> TakeAsync(
        MessagingChannel channel, MessagingContact contact, UserAccount? sender, string? email, InboundMessage message, string? text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(message);
        if (!VirtualAgentConversations.ModuleLicensed(services) || !await VirtualAgentConversations.FeatureAvailableAsync(services, cancellationToken))
        {
            return VirtualAgentTake.Declined;
        }

        var now = time.GetUtcNow();
        var session = await db.ChatSessions.FirstOrDefaultAsync(c => c.MessagingContactId == contact.Id && c.State == ChatState.Assistant, cancellationToken);
        if (sender is not null && MessagingIntake.LeadingTicketNumber(text) is { } number
            && await db.Tickets.AnyAsync(t => t.Number == number && t.RequesterId == sender.Id, cancellationToken))
        {
            // The person writes to one of their tickets: that ticket's conversation, as before.
            if (session is not null)
            {
                End(session, now);
            }

            return VirtualAgentTake.Declined;
        }

        if (session is null)
        {
            if (message.Media is not null || string.IsNullOrEmpty(text))
            {
                return VirtualAgentTake.Declined;
            }

            if (channel.Kind != MessagingKind.Teams && sender is not null && contact.TicketId is { } current
                && await db.Tickets.AnyAsync(t => t.Id == current && t.RequesterId == sender.Id && t.State != TicketState.Resolved && t.State != TicketState.Closed, cancellationToken))
            {
                return VirtualAgentTake.Declined;
            }

            session = new ChatSession
            {
                TenantId = channel.TenantId,
                Channel = channel.Kind switch { MessagingKind.WhatsApp => ConversationChannel.WhatsApp, MessagingKind.Sms => ConversationChannel.Sms, _ => ConversationChannel.Teams },
                MessagingChannelId = channel.Id,
                MessagingContactId = contact.Id,
                GroupId = channel.GroupId,
                VisitorUserId = sender?.Id,
                VisitorName = IncidentIntake.Clean(sender?.DisplayName ?? message.Name ?? contact.Address, ChatSession.NameMaxLength),
                VisitorEmail = (sender?.Email ?? email ?? string.Empty).Trim().ToLowerInvariant(),
                Language = text is { Length: > 0 } && Zelvo.Ai.Features.AiText.ContainsArabic(text) ? LocalizedText.Arabic : sender?.PreferredLanguage is LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English,
                State = ChatState.Assistant,
                StartedAt = now,
                LastVisitorActivityAt = now,
            };
            db.ChatSessions.Add(session);
        }

        session.LastVisitorActivityAt = now;
        if (message.Media is not null)
        {
            // A recording or file is for a person: the conversation becomes the ticket, which takes the file (E3).
            await conversations.TicketFromConversationAsync(session, ConversationState.Read(session.Collected), sender, cancellationToken);
            return VirtualAgentTake.HandedOver;
        }

        db.ChatMessages.Add(new ChatMessage { TenantId = channel.TenantId, SessionId = session.Id, Sender = ChatSender.Visitor, Body = IncidentIntake.Clean(text!, ChatMessage.BodyMaxLength), CreatedAt = now });
        session.AnswerDueAt ??= now;
        await db.SaveChangesAsync(cancellationToken);
        signal.Wake();
        return VirtualAgentTake.Taken;
    }

    private void End(ChatSession session, DateTimeOffset now)
    {
        session.State = ChatState.Ended;
        session.EndedAt = now;
        session.EndedBy = ChatEndedBy.Visitor;
        session.AnswerDueAt = null;
        db.ChatMessages.Add(new ChatMessage { TenantId = session.TenantId, SessionId = session.Id, Sender = ChatSender.System, Body = string.Empty, Event = ChatEvents.Ended, CreatedAt = now });
    }
}

/// <summary>Wakes <see cref="VirtualAgentJobs"/> when a message waits for an answer.</summary>
internal sealed class VirtualAgentSignal : IDisposable
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        if (_signal.CurrentCount == 0)
        {
            try
            {
                _signal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already woken.
            }
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _signal.Dispose();
}

/// <summary>
/// Task V1: answers the virtual agent's WhatsApp, SMS and Teams conversations in the background,
/// as soon as a message waits (woken by <see cref="VirtualAgentSignal"/>, else every
/// <c>VirtualAgent:Interval</c>, 2 seconds by default), tenant by tenant
/// (<c>zelvo_virtual_agent_due_tenants()</c>), each conversation under a two-minute lease
/// (<c>FOR UPDATE SKIP LOCKED</c>) so several API instances share the work. The answers go out
/// through E3's queue. Does nothing without module 23 in the license.
/// </summary>
internal sealed partial class VirtualAgentJobs(IServiceScopeFactory scopes, VirtualAgentSignal signal, IConfiguration configuration, ILogger<VirtualAgentJobs> logger, TimeProvider time)
    : BackgroundService
{
    /// <summary>How long a conversation is leased while it is answered.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("VirtualAgent:Jobs:Enabled", true))
        {
            return;
        }

        var interval = configuration.GetValue("VirtualAgent:Interval", TimeSpan.FromSeconds(2));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await signal.WaitAsync(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Answers every waiting conversation once (tests call it); returns how many were answered.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.VirtualAgent))
        {
            return 0;
        }

        var answered = 0;
        foreach (var (id, slug) in await TenantsAsync(cancellationToken))
        {
            answered += await RunTenantAsync(id, slug, cancellationToken);
        }

        return answered;
    }

    private async Task<int> RunTenantAsync(Guid tenantId, string slug, CancellationToken cancellationToken)
    {
        var answered = 0;
        for (var i = 0; i < 100; i++)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
            scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "virtual-agent", "Virtual agent");
            var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
            var now = time.GetUtcNow();
            var leased = await db.Database.SqlQuery<Guid>($"""
                UPDATE chat_sessions SET lease_until = {now + Lease}
                WHERE id = (SELECT id FROM chat_sessions
                            WHERE answer_due_at IS NOT NULL AND answer_due_at <= {now} AND (lease_until IS NULL OR lease_until < {now})
                            ORDER BY answer_due_at LIMIT 1 FOR UPDATE SKIP LOCKED)
                RETURNING id AS "Value"
                """).ToListAsync(cancellationToken);
            if (leased.Count == 0)
            {
                return answered;
            }

            var session = await db.ChatSessions.SingleAsync(c => c.Id == leased[0], cancellationToken);
            var due = session.AnswerDueAt;
            // Task T1: answers use only what this person may see: their client's records, or the organisation's own.
            var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            if (session.VisitorUserId is { } known)
            {
                await ClientAccessRules.ActForPersonAsync(tenant, db, known, cancellationToken);
            }
            else if (await tenant.HasClientsAsync(db, cancellationToken))
            {
                tenant.SetClients(session.ClientId is { } visited ? ClientScope.Only(visited) : ClientScope.Own);
            }

            try
            {
                if (session.State == ChatState.Assistant)
                {
                    await scope.ServiceProvider.GetRequiredService<VirtualAgentConversations>().AnswerAsync(session, cancellationToken);
                    answered++;
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // The person wrote again meanwhile: answered on the next round, with the new message.
                await db.ChatSessions.Where(c => c.Id == session.Id).ExecuteUpdateAsync(set => set.SetProperty(c => c.LeaseUntil, (DateTimeOffset?)null), cancellationToken);
                continue;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogAnswerFailed(logger, session.Id, exception);
            }

            // Messages that came in while answering keep the conversation waiting.
            await db.ChatSessions.Where(c => c.Id == session.Id)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(c => c.AnswerDueAt, c => c.AnswerDueAt <= due || c.State != ChatState.Assistant ? null : c.AnswerDueAt)
                    .SetProperty(c => c.LeaseUntil, (DateTimeOffset?)null), cancellationToken);
        }

        return answered;
    }

    private async Task<List<(Guid Id, string Slug)>> TenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_virtual_agent_due_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The virtual agent job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The virtual agent could not answer conversation {SessionId}.")]
    private static partial void LogAnswerFailed(ILogger logger, Guid sessionId, Exception exception);
}
