using Zelvo.Data.Auditing;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.StatusPage;

/// <summary>How a subscriber gets status updates (task N4, decision 8).</summary>
public enum SubscriptionChannel
{
    /// <summary>Email, confirmed by a link.</summary>
    Email,

    /// <summary>SMS through the tenant's E3 SMS channel, confirmed by a code.</summary>
    Sms,

    /// <summary>WhatsApp through the tenant's E3 WhatsApp channel, confirmed by a code.</summary>
    WhatsApp,
}

/// <summary>Where a subscription is.</summary>
public enum SubscriberState
{
    /// <summary>Waiting for the link or code to be confirmed.</summary>
    Pending,

    /// <summary>Confirmed: gets updates.</summary>
    Active,
}

/// <summary>
/// A subscriber of the public status page (module 26, task N4; decision 8 of the Phase 3 plan): a
/// visitor or signed-in person who gets updates of all components or chosen ones by email, SMS or
/// WhatsApp in their language, after confirming the address. Recorded with the privacy notice they
/// accepted (F5); kept until they unsubscribe (every message carries a one-click link) or the
/// tenant's retention period ends; in F5's copy of the person's data and removed by erasure.
/// Unsubscribing deletes the row.
/// </summary>
public sealed class StatusSubscriber : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Address"/>.</summary>
    public const int AddressMaxLength = 254;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Email, SMS or WhatsApp.</summary>
    public SubscriptionChannel Channel { get; init; }

    /// <summary>The email address (lower case) or the phone number (E.164).</summary>
    [SensitiveData]
    public required string Address { get; init; }

    /// <summary>The language of the messages (en or ar).</summary>
    public required string Language { get; set; }

    /// <summary>The components as a JSON list of ids; empty for all.</summary>
    public string ComponentIds { get; set; } = "[]";

    /// <summary>Pending or active.</summary>
    public SubscriberState State { get; set; } = SubscriberState.Pending;

    /// <summary>The signed-in person who subscribed, if any.</summary>
    public Guid? UserId { get; set; }

    /// <summary>SHA-256 of the confirmation link's token or of the confirmation code.</summary>
    [SensitiveData]
    public string? ConfirmationHash { get; set; }

    /// <summary>When the link or code stops working.</summary>
    public DateTimeOffset? ConfirmationExpiresAt { get; set; }

    /// <summary>Wrong codes entered.</summary>
    public int ConfirmationAttempts { get; set; }

    /// <summary>
    /// The token of the one-click unsubscribe link in every message. Kept as it is, because each
    /// message carries it; it can only end this subscription.
    /// </summary>
    [SensitiveData]
    public required string UnsubscribeToken { get; init; }

    /// <summary>The privacy notice version accepted (F5), if one was published.</summary>
    public Guid? PrivacyNoticeId { get; set; }

    /// <summary>When it was asked for.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was confirmed.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>When the last update was sent.</summary>
    public DateTimeOffset? LastSentAt { get; set; }
}

/// <summary>What a delivery carries.</summary>
public enum StatusDeliveryKind
{
    /// <summary>The confirmation link or code.</summary>
    Confirmation,

    /// <summary>An update of a status incident or maintenance notice.</summary>
    Update,
}

/// <summary>Where a delivery is.</summary>
public enum StatusDeliveryStatus
{
    /// <summary>Waiting to be sent (again).</summary>
    Pending,

    /// <summary>Sent by email, or handed to the SMS or WhatsApp channel (which retries itself).</summary>
    Sent,

    /// <summary>Given up.</summary>
    Failed,

    /// <summary>Not sent: the subscriber or channel is gone.</summary>
    Skipped,
}

/// <summary>
/// One message to one subscriber (task N4), sent by the worker with retries: emails through B5's
/// sender, SMS and WhatsApp through E3's channel messages. Kept 30 days.
/// </summary>
public sealed class StatusDelivery : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Error"/>.</summary>
    public const int ErrorMaxLength = 500;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The subscriber.</summary>
    public Guid SubscriberId { get; init; }

    /// <summary>Confirmation or update.</summary>
    public StatusDeliveryKind Kind { get; init; }

    /// <summary>The update it carries.</summary>
    public Guid? UpdateId { get; init; }

    /// <summary>The confirmation code (SMS and WhatsApp only), cleared once sent.</summary>
    public string? Code { get; set; }

    /// <summary>The confirmation link's token (email only), cleared once sent.</summary>
    public string? Token { get; set; }

    /// <summary>Where it is.</summary>
    public StatusDeliveryStatus Status { get; set; } = StatusDeliveryStatus.Pending;

    /// <summary>Attempts made.</summary>
    public int Attempts { get; set; }

    /// <summary>When to try (again).</summary>
    public DateTimeOffset? NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Held by a worker until then.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>Why the last attempt failed; never the message.</summary>
    public string? Error { get; set; }

    /// <summary>The E3 channel message it was handed to.</summary>
    public long? ChannelMessageId { get; set; }

    /// <summary>When it was queued.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was sent or handed over.</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>
/// The static copy of a tenant's status page (task N4, decision 5): when it was last published to
/// the operator's target, the hash of what was published and the last error.
/// </summary>
public sealed class StatusSnapshot : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Error"/>.</summary>
    public const int ErrorMaxLength = 500;

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>When it was last published.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>SHA-256 of the files last published.</summary>
    public string? ContentHash { get; set; }

    /// <summary>When the last attempt was made.</summary>
    public DateTimeOffset? AttemptedAt { get; set; }

    /// <summary>Why the last attempt failed.</summary>
    public string? Error { get; set; }
}

/// <summary>The names of status incident states in English and Arabic (tasks N3 and N4).</summary>
public static class StatusTexts
{
    /// <summary>A state's name.</summary>
    public static Localization.LocalizedText StateName(StatusIncidentState state) => state switch
    {
        StatusIncidentState.Investigating => new("Investigating", "قيد التحقق"),
        StatusIncidentState.Identified => new("Identified", "تم تحديد السبب"),
        StatusIncidentState.Monitoring => new("Monitoring", "قيد المتابعة"),
        StatusIncidentState.Resolved => new("Resolved", "تم الحل"),
        StatusIncidentState.Scheduled => new("Scheduled", "مجدولة"),
        StatusIncidentState.InProgress => new("In progress", "جارية"),
        _ => new("Completed", "مكتملة"),
    };
}
