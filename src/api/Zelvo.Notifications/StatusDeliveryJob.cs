using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Zelvo.Channels.Messaging;
using Zelvo.Data;
using Zelvo.Data.Channels;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tenancy;

namespace Zelvo.Notifications;

/// <summary>
/// Worker job of the status page's subscriptions (module 26, task N4; decision 8): sends each
/// queued message to its subscriber in their language, with a one-click unsubscribe link: emails
/// through B5's sender (the tenant's letterhead, sender domain and DKIM; retries like notification
/// emails), SMS and WhatsApp handed to E3's channel messages, which send them with their own
/// retries (WhatsApp through the Meta-approved template mapped to <c>status.confirm</c> or
/// <c>status.update</c>, or the default template). Several workers share the work through leases;
/// deliveries are kept 30 days.
/// </summary>
public sealed partial class StatusDeliveryJob(IServiceScopeFactory scopes, NotificationOptions options, ILogger<StatusDeliveryJob> logger, TimeProvider time)
    : BackgroundService
{
    /// <summary>How often the job runs.</summary>
    public static TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How long deliveries are kept.</summary>
    public static TimeSpan Retention { get; } = TimeSpan.FromDays(30);

    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Sends due deliveries now; returns how many were handled.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var handled = 0;
        foreach (var (tenantId, slug) in await TenantsAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await ClaimAsync(tenantId, slug, cancellationToken).ConfigureAwait(false) is { } id)
            {
                await SendAsync(tenantId, slug, id, cancellationToken).ConfigureAwait(false);
                handled++;
            }

            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
            var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
            var before = time.GetUtcNow() - Retention;
            await db.StatusDeliveries.Where(d => d.CreatedAt < before && d.Status != StatusDeliveryStatus.Pending).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }

        return handled;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<List<(Guid, string)>> TenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_status_delivery_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    private async Task<Guid?> ClaimAsync(Guid tenantId, string slug, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        var now = time.GetUtcNow();
        var lease = now + Lease;
        var ids = await db.Database.SqlQuery<Guid>($"""
            UPDATE status_deliveries SET lease_until = {lease}, attempts = attempts + 1
            WHERE id = (SELECT id FROM status_deliveries
                        WHERE status = 'Pending' AND next_attempt_at <= {now} AND (lease_until IS NULL OR lease_until < {now})
                        ORDER BY next_attempt_at LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        return ids.Count == 0 ? null : ids[0];
    }

    /// <summary>The status page's own host (Settings → Status page), read from the tenant's settings.</summary>
    private static async Task<string?> HostAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var json = await db.TenantSettings.AsNoTracking().Where(s => s.Key == "statuspage.settings").Select(s => s.Value).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return json is null ? null : JsonNode.Parse(json)?["host"]?.GetValue<string>();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task SendAsync(Guid tenantId, string slug, Guid id, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ZelvoDbContext>();
        var delivery = await db.StatusDeliveries.SingleAsync(d => d.Id == id, cancellationToken).ConfigureAwait(false);
        var subscriber = await db.StatusSubscribers.SingleOrDefaultAsync(s => s.Id == delivery.SubscriberId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        delivery.LeaseUntil = null;
        var update = delivery.UpdateId is { } updateId ? await db.StatusIncidentUpdates.AsNoTracking().SingleOrDefaultAsync(u => u.Id == updateId, cancellationToken).ConfigureAwait(false) : null;
        var notice = update is null ? null : await db.StatusIncidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == update.StatusIncidentId, cancellationToken).ConfigureAwait(false);
        if (subscriber is null || (delivery.Kind == StatusDeliveryKind.Update && (notice is null || subscriber.State != SubscriberState.Active))
            || (delivery.Kind == StatusDeliveryKind.Confirmation && subscriber.State != SubscriberState.Pending))
        {
            Finish(delivery, StatusDeliveryStatus.Skipped, "The subscription or the update is gone.");
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var language = subscriber.Language == LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;
        var arabic = language == LocalizedText.Arabic;
        var host = await HostAsync(db, cancellationToken).ConfigureAwait(false);
        var composer = services.GetRequiredService<NotificationComposer>();
        // Task T2: a client's subscribers get its own host and look.
        var root = subscriber.ClientId is not null ? await composer.PortalAsync(subscriber.ClientId, cancellationToken).ConfigureAwait(false)
            : host is null ? options.WebUrl : new Uri($"https://{host}/");
        var page = new Uri(root, $"{language}/status");
        var unsubscribe = new Uri(root, $"{language}/status/unsubscribe?token={subscriber.UnsubscribeToken}");
        var letterhead = await composer.LetterheadAsync(cancellationToken, subscriber.ClientId).ConfigureAwait(false);
        var organisation = (arabic ? letterhead.Name.Ar : letterhead.Name.En) ?? letterhead.Name.En ?? letterhead.Name.Ar ?? letterhead.Fallback;
        static string Of(LocalizedText text, bool arabic) => (arabic ? text.Ar ?? text.En : text.En ?? text.Ar) ?? string.Empty;
        // Text from people never forms placeholders.
        static string Plain(string text) => text.Replace("{{", "{ {", StringComparison.Ordinal);

        string subject;
        string body;
        Uri action;
        string actionLabel;
        if (delivery.Kind == StatusDeliveryKind.Confirmation)
        {
            subject = arabic ? $"تأكيد الاشتراك في تحديثات حالة خدمات {organisation}" : $"Confirm your {organisation} status updates";
            body = arabic
                ? "طلبتم تلقي تحديثات صفحة الحالة. يرجى تأكيد الاشتراك. إذا لم تطلبوا ذلك، فتجاهلوا هذه الرسالة."
                : "You asked to get updates from the status page. Please confirm your subscription. If you did not ask for this, ignore this message.";
            action = new Uri(root, $"{language}/status/confirm?token={delivery.Token}");
            actionLabel = arabic ? "تأكيد الاشتراك" : "Confirm subscription";
        }
        else
        {
            var state = Of(StatusTexts.StateName(update!.State), arabic);
            subject = $"{Of(notice!.Title, arabic)} - {state}";
            var componentIds = JsonSerializer.Deserialize<List<Guid>>(notice.ComponentIds, Json) ?? [];
            var names = await db.StatusComponents.AsNoTracking().Where(c => componentIds.Contains(c.Id)).Select(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
            body = Of(update.Body, arabic);
            if (names.Count > 0)
            {
                body += "\n\n" + (arabic ? "الخدمات المتأثرة: " : "Affects: ") + string.Join(arabic ? "، " : ", ", names.Select(n => Of(n, arabic)));
            }

            action = new Uri(page, $"#notice-{notice.Id}");
            actionLabel = arabic ? "عرض صفحة الحالة" : "View the status page";
        }

        if (subscriber.Channel == SubscriptionChannel.Email)
        {
            await EmailAsync(services, composer, letterhead, delivery, subscriber, language, Plain(subject), Plain(body), action, actionLabel, unsubscribe, now, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var text = delivery.Kind == StatusDeliveryKind.Confirmation
                ? (arabic ? $"رمز تأكيد الاشتراك في تحديثات حالة خدمات {organisation}: {delivery.Code}" : $"Your code for {organisation} status updates: {delivery.Code}")
                : $"{subject}\n{body}\n{action.AbsoluteUri}\n{(arabic ? "لإلغاء الاشتراك" : "Unsubscribe")}: {unsubscribe.AbsoluteUri}";
            await HandOverAsync(db, delivery, subscriber, text, language, now, cancellationToken).ConfigureAwait(false);
        }

        if (delivery.Status == StatusDeliveryStatus.Sent)
        {
            delivery.Code = null;
            delivery.Token = null;
            if (delivery.Kind == StatusDeliveryKind.Update)
            {
                subscriber.LastSentAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task EmailAsync(
        IServiceProvider services, NotificationComposer composer, TenantLetterhead letterhead, StatusDelivery delivery, StatusSubscriber subscriber, string language,
        string subject, string body, Uri action, string actionLabel, Uri unsubscribe, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var format = await composer.FormatAsync(new UserAccount { Subject = "status-subscriber", PreferredLanguage = language }, cancellationToken, language).ConfigureAwait(false);
        var rendered = NotificationRenderer.Render(new TemplateText(subject, body, string.Empty, actionLabel), new Dictionary<string, PlaceholderValue>(), format, letterhead,
            new NotificationLinks(action, null, unsubscribe, language == LocalizedText.Arabic ? "إلغاء الاشتراك" : "Unsubscribe"));
        var message = await services.GetRequiredService<NotificationProcessor>().MessageAsync(subscriber.Address, language, rendered.Subject, rendered.Html, rendered.Text,
            $"zelvo.status.{delivery.TenantId:N}.{delivery.Id:N}", cancellationToken, subscriber.ClientId).ConfigureAwait(false);
        var result = await services.GetRequiredService<IEmailSender>().SendAsync(message, cancellationToken).ConfigureAwait(false);
        delivery.Error = result.Error is { Length: > StatusDelivery.ErrorMaxLength } error ? error[..StatusDelivery.ErrorMaxLength] : result.Error;
        if (result.Sent)
        {
            delivery.Status = StatusDeliveryStatus.Sent;
            delivery.SentAt = now;
            delivery.NextAttemptAt = null;
        }
        else if (result.Permanent || delivery.Attempts > options.RetryDelays.Count)
        {
            Finish(delivery, StatusDeliveryStatus.Failed, delivery.Error);
        }
        else
        {
            delivery.NextAttemptAt = now + options.RetryDelays[delivery.Attempts - 1];
        }
    }

    // SMS and WhatsApp: E3's channel messages send with their own retries; WhatsApp needs a template, as subscribers never wrote first.
    private static async Task HandOverAsync(
        ZelvoDbContext db, StatusDelivery delivery, StatusSubscriber subscriber, string text, string language, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var kind = subscriber.Channel == SubscriptionChannel.Sms ? MessagingKind.Sms : MessagingKind.WhatsApp;
        var channel = await db.MessagingChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Active && c.Kind == kind, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            Finish(delivery, StatusDeliveryStatus.Skipped, "no-channel");
            return;
        }

        string? payload = null;
        if (kind == MessagingKind.WhatsApp)
        {
            var settings = MessagingSettings.Read(channel.Settings).WhatsApp ?? new WhatsAppSettings();
            var eventType = delivery.Kind == StatusDeliveryKind.Confirmation ? NotificationEvents.StatusConfirm : NotificationEvents.StatusUpdate;
            if (settings.TemplateFor(eventType) is not { } template)
            {
                Finish(delivery, StatusDeliveryStatus.Failed, "no-template");
                return;
            }

            payload = new JsonObject { ["name"] = template, ["language"] = settings.CodeFor(language) }.ToJsonString();
        }

        var message = new ChannelMessage
        {
            TenantId = delivery.TenantId,
            ChannelId = channel.Id,
            Direction = MessageDirection.Out,
            Kind = payload is null ? ChannelMessageKind.Text : ChannelMessageKind.Template,
            Address = subscriber.Address,
            Text = text.Length <= ChannelMessage.TextMaxLength ? text : text[..ChannelMessage.TextMaxLength],
            Payload = payload,
            Language = language,
            Status = ChannelMessageStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now,
        };
        db.ChannelMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        delivery.ChannelMessageId = message.Id;
        delivery.Status = StatusDeliveryStatus.Sent;
        delivery.SentAt = now;
        delivery.NextAttemptAt = null;
    }

    private static void Finish(StatusDelivery delivery, StatusDeliveryStatus status, string? error)
    {
        delivery.Status = status;
        delivery.Error = error;
        delivery.NextAttemptAt = null;
        delivery.Code = null;
        delivery.Token = null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending status page updates failed; trying again shortly.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
