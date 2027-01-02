using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Channels;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Security.RateLimiting;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Channels;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;

namespace Zelvo.Api.StatusPage;

/// <summary>A new subscription to the status page.</summary>
public sealed class SubscribeRequest
{
    /// <summary>Email (default), Sms or WhatsApp.</summary>
    public SubscriptionChannel Channel { get; init; } = SubscriptionChannel.Email;

    /// <summary>The email address or phone number (signed-in people may leave the email out for their own).</summary>
    [StringLength(StatusSubscriber.AddressMaxLength)]
    public string? Address { get; init; }

    /// <summary>en or ar (default: the signed-in person's language, else the tenant's).</summary>
    public string? Language { get; init; }

    /// <summary>Components to follow; none for all.</summary>
    [MaxLength(StatusComponent.MaxPerTenant)]
    public IReadOnlyList<Guid>? ComponentIds { get; init; }

    /// <summary>The visitor accepted the published privacy notice (F5).</summary>
    public bool? PrivacyNoticeAccepted { get; init; }
}

/// <summary>Confirms a subscription: the email link's token, or the subscription and its code.</summary>
public sealed class ConfirmSubscriptionRequest
{
    /// <summary>The token of the email's link.</summary>
    [StringLength(64)]
    public string? Token { get; init; }

    /// <summary>The subscription (SMS and WhatsApp).</summary>
    public Guid? SubscriptionId { get; init; }

    /// <summary>The code sent by SMS or WhatsApp.</summary>
    [StringLength(10)]
    public string? Code { get; init; }
}

/// <summary>Ends a subscription with the link's token.</summary>
public sealed class UnsubscribeRequest
{
    /// <summary>The token of the message's unsubscribe link.</summary>
    [Required]
    [StringLength(64)]
    public string? Token { get; init; }
}

/// <summary>A subscription asked for: confirm it with the email's link or the code sent.</summary>
internal sealed record SubscribeResponse(Guid SubscriptionId, SubscriptionChannel Channel, string ConfirmWith);

/// <summary>A confirmed subscription.</summary>
internal sealed record ConfirmedResponse(SubscriptionChannel Channel, SubscriberState State);

/// <summary>Subscribers per channel, without their addresses.</summary>
internal sealed record SubscriberCountsResponse(IReadOnlyList<SubscriberCount> Channels);

/// <summary>Subscribers of one channel.</summary>
internal sealed record SubscriberCount(SubscriptionChannel Channel, int Active, int Pending);

/// <summary>
/// Subscriptions to the status page (module 26, task N4; decision 8): visitors and signed-in people
/// subscribe to all components or chosen ones by email (a confirmation link), SMS or WhatsApp (a
/// code), in their language, with the privacy notice accepted; every message carries a one-click
/// unsubscribe link. Rate limited per client address and per address or number; addresses never
/// leave Zelvo except to be written to.
/// </summary>
internal static class StatusSubscriptions
{
    /// <summary>Subscriptions a client address may ask for per hour.</summary>
    public const int PerClientPerHour = 10;

    /// <summary>Confirmation messages one address or number may get per hour.</summary>
    public const int PerAddressPerHour = 3;

    /// <summary>Wrong codes before a pending subscription stops accepting them.</summary>
    public const int MaxCodeAttempts = 5;

    /// <summary>How long an email link works.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(24);

    /// <summary>How long a code works.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Unconfirmed subscriptions are removed after this.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromDays(7);

    public static RouteGroupBuilder MapStatusSubscriptionEndpoints(this RouteGroupBuilder group)
    {
        var subscriptions = group.MapGroup("/public/status/subscriptions").WithTags("Status page").RequireTenant();
        subscriptions.MapPost("/", SubscribeAsync).WithName("SubscribeToStatus")
            .WithSummary("Subscribes to the status page's updates by email (a confirmation link is sent), SMS or WhatsApp (a code is sent; needs the tenant's E3 channel), for all components or chosen ones, in English or Arabic. Open to visitors, who accept the published privacy notice. Rate limited per client address and per address or number. Answers alike whether or not the address already subscribed.")
            .AllowAnonymousAccess().Produces<SubscribeResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();
        subscriptions.MapPost("/confirm", ConfirmAsync).WithName("ConfirmStatusSubscription")
            .WithSummary("Confirms a subscription with the email link's token, or with the subscription and the code sent by SMS or WhatsApp (five tries; codes work 15 minutes, links 24 hours). Wrong or expired ones answer 404 alike.")
            .AllowAnonymousAccess().FindsBySecret().Produces<ConfirmedResponse>();
        subscriptions.MapPost("/unsubscribe", UnsubscribeAsync).WithName("UnsubscribeFromStatus")
            .WithSummary("Ends a subscription with the token of a message's unsubscribe link (one click, no sign-in); the subscriber is removed. Answers 204 whether or not the token was known.")
            .AllowAnonymousAccess().FindsBySecret().Produces(StatusCodes.Status204NoContent);
        group.MapGet("/status-page/subscribers", CountsAsync).WithTags("Status page").RequireTenant().WithName("CountStatusSubscribers")
            .WithSummary("How many people subscribe per channel (active and waiting for confirmation), never their addresses.")
            .RequirePermission(Permissions.StatusPageManage).Produces<SubscriberCountsResponse>();
        return group;
    }

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string CodeHash(Guid id, string code) => Hash($"{id:N}:{code.Trim()}");

    private static IResult NotFound() => ApiProblem.Create(StatusCodes.Status404NotFound, "subscription-not-found", "The link or code is wrong or no longer works.");

    internal static async Task<IResult> SubscribeAsync(
        SubscribeRequest request, HttpContext http, ZelvoDbContext db, ITenantContext tenant, CurrentUser user, Settings.TenantSettingsStore settings, IRateLimitStore limits,
        CancellationToken cancellationToken)
    {
        if (await ChatEndpoints.LimitedAsync(limits, http, "status-subscribe", http.Connection.RemoteIpAddress?.ToString(), PerClientPerHour, TimeSpan.FromHours(1), cancellationToken) is { } limited)
        {
            return limited;
        }

        if (!(await settings.GetAsync(StatusPageSettings.Page, cancellationToken)).Enabled)
        {
            return ApiProblem.Create(StatusCodes.Status404NotFound, "status-page-off", "This organisation does not show a status page.");
        }

        string? address;
        if (request.Channel == SubscriptionChannel.Email)
        {
            address = (string.IsNullOrWhiteSpace(request.Address) ? user.Account?.Email : request.Address)?.Trim().ToLowerInvariant();
            if (!MailboxEndpoints.IsAddress(address))
            {
                return UserEndpoints.Validation("address", "Enter your email address.");
            }
        }
        else
        {
            address = request.Address is null ? null : Zelvo.Tickets.Forms.FieldFormats.Phone(request.Address);
            if (address is null)
            {
                return UserEndpoints.Validation("address", "Enter your mobile number, for example +971 50 123 4567.");
            }

            var kind = request.Channel == SubscriptionChannel.Sms ? MessagingKind.Sms : MessagingKind.WhatsApp;
            if (!await db.MessagingChannels.AnyAsync(c => c.Active && c.Kind == kind, cancellationToken))
            {
                return ApiProblem.Create(StatusCodes.Status409Conflict, "channel-unavailable", "Updates by this channel are not offered.");
            }
        }

        var components = (request.ComponentIds ?? []).Distinct().ToList();
        if (await db.StatusComponents.CountAsync(c => components.Contains(c.Id) && c.Active, cancellationToken) != components.Count)
        {
            return UserEndpoints.Validation("componentIds", "Choose services shown on the status page.");
        }

        var (noticeProblem, notice) = user.Account is null ? await Privacy.PrivacyConsents.VisitorCheckAsync(db, request.PrivacyNoticeAccepted, cancellationToken, tenant.Clients.OneClient) : (null, null);
        if (noticeProblem is not null)
        {
            return noticeProblem;
        }

        if (await ChatEndpoints.LimitedAsync(limits, http, "status-subscribe-address", address, PerAddressPerHour, TimeSpan.FromHours(1), cancellationToken) is { } tooMany)
        {
            return tooMany;
        }

        var language = request.Language is LocalizedText.English or LocalizedText.Arabic ? request.Language
            : user.Account?.PreferredLanguage is LocalizedText.English or LocalizedText.Arabic ? user.Account.PreferredLanguage
            : await settings.GetAsync(Settings.LocalizationSettings.DefaultLanguage, cancellationToken);
        var confirmWith = request.Channel == SubscriptionChannel.Email ? "link" : "code";
        var now = DateTimeOffset.UtcNow;
        var subscriber = await db.StatusSubscribers.SingleOrDefaultAsync(s => s.Channel == request.Channel && s.Address == address, cancellationToken);
        if (subscriber is { State: SubscriberState.Active })
        {
            // Nothing changes without a confirmation, and the answer does not say the address subscribed already.
            return TypedResults.Accepted((string?)null, new SubscribeResponse(subscriber.Id, subscriber.Channel, confirmWith));
        }

        if (subscriber is null)
        {
            subscriber = new StatusSubscriber
            {
                Channel = request.Channel, Address = address!, Language = language, UnsubscribeToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
            };
            db.StatusSubscribers.Add(subscriber);
        }

        subscriber.Language = language;
        subscriber.ComponentIds = StatusPageCore.Json(components);
        subscriber.UserId = user.Account?.Id ?? subscriber.UserId;
        subscriber.PrivacyNoticeId = notice?.Id ?? subscriber.PrivacyNoticeId;
        subscriber.ConfirmationAttempts = 0;
        var delivery = new StatusDelivery { SubscriberId = subscriber.Id, Kind = StatusDeliveryKind.Confirmation, NextAttemptAt = now };
        if (request.Channel == SubscriptionChannel.Email)
        {
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            subscriber.ConfirmationHash = Hash(token);
            subscriber.ConfirmationExpiresAt = now + LinkLifetime;
            delivery.Token = token;
        }
        else
        {
            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            subscriber.ConfirmationHash = CodeHash(subscriber.Id, code);
            subscriber.ConfirmationExpiresAt = now + CodeLifetime;
            delivery.Code = code;
        }

        // Earlier confirmations of this subscription are not sent any more.
        await db.StatusDeliveries.Where(d => d.SubscriberId == subscriber.Id && d.Kind == StatusDeliveryKind.Confirmation && d.Status == StatusDeliveryStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, StatusDeliveryStatus.Skipped).SetProperty(d => d.Code, (string?)null).SetProperty(d => d.Token, (string?)null), cancellationToken);
        db.StatusDeliveries.Add(delivery);
        Privacy.PrivacyConsents.RecordVisitor(db, notice, $"status-subscriber:{subscriber.Id}", Data.Privacy.ConsentChannel.StatusSubscription);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Accepted((string?)null, new SubscribeResponse(subscriber.Id, subscriber.Channel, confirmWith));
    }

    internal static async Task<IResult> ConfirmAsync(
        ConfirmSubscriptionRequest request, HttpContext http, ZelvoDbContext db, IRateLimitStore limits, CancellationToken cancellationToken)
    {
        if (await ChatEndpoints.LimitedAsync(limits, http, "status-confirm", http.Connection.RemoteIpAddress?.ToString(), 30, TimeSpan.FromMinutes(10), cancellationToken) is { } limited)
        {
            return limited;
        }

        var now = DateTimeOffset.UtcNow;
        StatusSubscriber? subscriber;
        if (request.Token is { Length: > 0 } token)
        {
            var hash = Hash(token.Trim());
            subscriber = await db.StatusSubscribers.SingleOrDefaultAsync(s => s.ConfirmationHash == hash && s.Channel == SubscriptionChannel.Email, cancellationToken);
            if (subscriber is { State: SubscriberState.Active })
            {
                return TypedResults.Ok(new ConfirmedResponse(subscriber.Channel, subscriber.State));
            }
        }
        else if (request.SubscriptionId is { } id && request.Code is { Length: > 0 } code)
        {
            subscriber = await db.StatusSubscribers.SingleOrDefaultAsync(s => s.Id == id && s.Channel != SubscriptionChannel.Email && s.State == SubscriberState.Pending, cancellationToken);
            if (subscriber is null || subscriber.ConfirmationAttempts >= MaxCodeAttempts || subscriber.ConfirmationHash is null)
            {
                return NotFound();
            }

            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(CodeHash(subscriber.Id, code)), Encoding.ASCII.GetBytes(subscriber.ConfirmationHash)))
            {
                subscriber.ConfirmationAttempts++;
                await db.SaveChangesAsync(cancellationToken);
                return NotFound();
            }
        }
        else
        {
            return UserEndpoints.Validation("token", "Give the link's token, or the subscription and its code.");
        }

        if (subscriber is null || subscriber.State != SubscriberState.Pending || subscriber.ConfirmationExpiresAt < now)
        {
            return NotFound();
        }

        subscriber.State = SubscriberState.Active;
        subscriber.ConfirmedAt = now;
        subscriber.ConfirmationExpiresAt = null;
        subscriber.ConfirmationAttempts = 0;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new ConfirmedResponse(subscriber.Channel, subscriber.State));
    }

    internal static async Task<IResult> UnsubscribeAsync(
        UnsubscribeRequest request, HttpContext http, ZelvoDbContext db, IRateLimitStore limits, CancellationToken cancellationToken)
    {
        if (await ChatEndpoints.LimitedAsync(limits, http, "status-unsubscribe", http.Connection.RemoteIpAddress?.ToString(), 30, TimeSpan.FromMinutes(10), cancellationToken) is { } limited)
        {
            return limited;
        }

        var token = request.Token!.Trim();
        var subscriber = await db.StatusSubscribers.SingleOrDefaultAsync(s => s.UnsubscribeToken == token, cancellationToken);
        if (subscriber is not null)
        {
            db.StatusSubscribers.Remove(subscriber);
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.NoContent();
    }

    internal static async Task<IResult> CountsAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var counts = await db.StatusSubscribers.AsNoTracking().GroupBy(s => new { s.Channel, s.State }).Select(g => new { g.Key.Channel, g.Key.State, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new SubscriberCountsResponse([.. Enum.GetValues<SubscriptionChannel>().Select(c => new SubscriberCount(
            c, counts.Where(x => x.Channel == c && x.State == SubscriberState.Active).Sum(x => x.Count),
            counts.Where(x => x.Channel == c && x.State == SubscriberState.Pending).Sum(x => x.Count)))]));
    }

    /// <summary>
    /// Queues the update for the active subscribers who follow one of the notice's components (or
    /// all); the worker sends them. Nothing while the page is off. Saving is the caller's.
    /// </summary>
    public static async Task QueueAsync(ZelvoDbContext db, StatusIncident notice, StatusIncidentUpdate update, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var page = await new Settings.TenantSettingsStore(db).GetAsync(StatusPageSettings.Page, cancellationToken).ConfigureAwait(false);
        if (!page.Enabled)
        {
            return;
        }

        var components = StatusPageCore.Ids(notice.ComponentIds).ToHashSet();
        var subscribers = await db.StatusSubscribers.AsNoTracking().Where(s => s.State == SubscriberState.Active).Select(s => new { s.Id, s.ComponentIds })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var subscriber in subscribers)
        {
            var follows = StatusPageCore.Ids(subscriber.ComponentIds);
            if (follows.Count == 0 || follows.Any(components.Contains))
            {
                db.StatusDeliveries.Add(new StatusDelivery { SubscriberId = subscriber.Id, Kind = StatusDeliveryKind.Update, UpdateId = update.Id, NextAttemptAt = now });
            }
        }
    }
}
