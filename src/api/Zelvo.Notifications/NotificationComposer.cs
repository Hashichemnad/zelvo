using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Notifications;
using Zelvo.Data.Sla;
using Zelvo.Tickets;

namespace Zelvo.Notifications;

/// <summary>
/// Writes notifications of the current tenant for a person: works out their language, calendar
/// and digits (their own choice, then the tenant default, then English, Gregorian and Western
/// digits: LANG-2, LANG-6, LANG-8), picks the tenant's template or Zelvo's default for that
/// language, and renders it. Used by the worker, and by the API for previews and test emails.
/// </summary>
public sealed class NotificationComposer(ZelvoDbContext db, NotificationOptions options)
{
    private readonly Dictionary<Guid, TenantDefaults> _defaults = [];

    /// <summary>The tenant's own wording of <paramref name="eventType"/> in <paramref name="language"/>, each field falling back to Zelvo's default.</summary>
    /// <remarks>Task T2: <paramref name="clientId"/>'s own wording comes first, for its people.</remarks>
    public async Task<TemplateText> TemplateAsync(string eventType, string language, CancellationToken cancellationToken, Guid? clientId = null)
    {
        if (clientId is { } client && await db.ClientNotificationTemplates.AsNoTracking()
            .FirstOrDefaultAsync(t => t.ClientId == client && t.EventType == eventType, cancellationToken).ConfigureAwait(false) is { } own)
        {
            return Effective(own, eventType, language);
        }

        var row = await db.NotificationTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.EventType == eventType, cancellationToken).ConfigureAwait(false);
        return Effective(row, eventType, language);
    }

    /// <summary>The wording of <paramref name="row"/> in <paramref name="language"/>, with Zelvo's default for missing fields.</summary>
    public static TemplateText Effective(INotificationWording? row, string eventType, string language)
    {
        var fallback = NotificationTexts.For(language).Templates[eventType];
        return row is null
            ? fallback
            : new TemplateText(
                row.Subject.Get(language) ?? fallback.Subject,
                row.Body.Get(language) ?? fallback.Body,
                row.InApp.Get(language) ?? fallback.InApp,
                row.Action.Get(language) ?? fallback.Action);
    }

    /// <summary>How <paramref name="user"/> reads notifications; <paramref name="language"/> overrides their language (previews).</summary>
    public async Task<RecipientFormat> FormatAsync(UserAccount user, CancellationToken cancellationToken, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var defaults = await DefaultsAsync(user.ClientId, cancellationToken).ConfigureAwait(false);
        var chosen = language is LocalizedText.English or LocalizedText.Arabic ? language
            : user.PreferredLanguage is LocalizedText.English or LocalizedText.Arabic ? user.PreferredLanguage
            : defaults.Language;
        return new(chosen, user.Calendar ?? defaults.Calendar, user.Digits ?? defaults.Digits, defaults.TimeZone);
    }

    /// <summary>The tenant's names for the letterhead, or those of <paramref name="clientId"/> when it has its own look (task T2).</summary>
    public async Task<TenantLetterhead> LetterheadAsync(CancellationToken cancellationToken, Guid? clientId = null) =>
        (await DefaultsAsync(clientId, cancellationToken).ConfigureAwait(false)).Letterhead;

    /// <summary>The address of the portal: the client's own verified host when it has one (task T2), else the installation's.</summary>
    public async Task<Uri> PortalAsync(Guid? clientId, CancellationToken cancellationToken) =>
        (await DefaultsAsync(clientId, cancellationToken).ConfigureAwait(false)).Portal;

    /// <summary>
    /// Renders <paramref name="template"/> for <paramref name="user"/> with <paramref name="values"/>
    /// (the recipient's name and the tenant's name are added) and a link to <paramref name="linkPath"/>.
    /// </summary>
    public async Task<RenderedNotification> RenderAsync(
        TemplateText template, IReadOnlyDictionary<string, PlaceholderValue> values, UserAccount user, RecipientFormat format, string? linkPath,
        CancellationToken cancellationToken, string? eventType = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(format);
        var defaults = await DefaultsAsync(user.ClientId, cancellationToken).ConfigureAwait(false);
        var letterhead = defaults.Letterhead;
        var all = new Dictionary<string, PlaceholderValue>(values, StringComparer.Ordinal)
        {
            [Placeholders.RecipientName] = PlaceholderValue.OfText(user.DisplayName ?? user.Email),
            [Placeholders.TenantName] = PlaceholderValue.OfText(letterhead.Name.HasAnyValue ? letterhead.Name : new LocalizedText(letterhead.Fallback, letterhead.Fallback)),
        };
        return NotificationRenderer.Render(template, all, format, letterhead, LinksFor(eventType, format.Language, linkPath, defaults.Portal));
    }

    /// <summary>
    /// The links of a notification in <paramref name="language"/>. Task C3: approval emails have
    /// Approve and Reject buttons; both open the approval in Zelvo with the choice made, and the
    /// approver signs in before it is recorded (WhatsApp and SMS carry the same two links, E3).
    /// </summary>
    public NotificationLinks LinksFor(string? eventType, string language, string? linkPath, Uri? portal = null)
    {
        var links = Links(language, linkPath, portal);
        if (eventType == NotificationEvents.ApprovalRequested && links.Action is { } approve)
        {
            links = links with
            {
                Action = new Uri(approve, "?decision=approve"),
                Secondary = new Uri(approve, "?decision=reject"),
                SecondaryLabel = NotificationTexts.For(language).Terms.GetValueOrDefault("approval.reject"),
            };
        }

        return links;
    }

    /// <summary>
    /// The wording of a workflow rule's notification (task C3): the rule's subject and message in
    /// <paramref name="language"/>, falling back to the other language; the subject is also the in-app text.
    /// </summary>
    public static TemplateText RuleTemplate(IReadOnlyDictionary<string, PlaceholderValue> values, string language)
    {
        ArgumentNullException.ThrowIfNull(values);
        string Pick(string key)
        {
            var value = values.GetValueOrDefault(key);
            var text = new LocalizedText(value?.En, value?.Ar);
            return text.GetOrFallback(language) ?? string.Empty;
        }

        var subject = Pick(Placeholders.RuleSubject);
        var action = NotificationTexts.For(language).Templates[NotificationEvents.RequestApproved].Action;
        return new TemplateText(subject, Pick(Placeholders.RuleBody), subject, action);
    }

    /// <summary>Links of an email in <paramref name="language"/>: the page at <paramref name="linkPath"/> and Account → Notifications.</summary>
    public NotificationLinks Links(string language, string? linkPath, Uri? portal = null) =>
        new(linkPath is null ? null : new Uri(portal ?? options.WebUrl, $"{language}/{linkPath.TrimStart('/')}"),
            new Uri(portal ?? options.WebUrl, $"{language}/account#notifications"));

    private async Task<TenantDefaults> DefaultsAsync(Guid? clientId, CancellationToken cancellationToken)
    {
        if (_defaults.TryGetValue(clientId ?? Guid.Empty, out var known))
        {
            return known;
        }

        var language = await TicketSettingKeys.ReadAsync(db, "localization.defaultLanguage", LocalizedText.English,
            v => v is LocalizedText.English or LocalizedText.Arabic, cancellationToken).ConfigureAwait(false);
        var calendar = await TicketSettingKeys.ReadAsync(db, "localization.defaultCalendar", CalendarSystem.Gregorian, Enum.IsDefined, cancellationToken)
            .ConfigureAwait(false);
        var digits = await TicketSettingKeys.ReadAsync(db, "localization.defaultDigits", DigitSystem.Western, Enum.IsDefined, cancellationToken)
            .ConfigureAwait(false);
        var zone = await db.BusinessCalendars.AsNoTracking().Where(c => c.IsDefault).Select(c => c.TimeZone)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? BusinessCalendar.DefaultTimeZone;
        var tenant = await db.Tenants.AsNoTracking().OrderBy(t => t.Id).Select(t => new { t.Name, t.Slug }).FirstAsync(cancellationToken).ConfigureAwait(false);
        // Task F1: the published branding colours the letterhead; its logo is embedded when sent.
        var look = await Zelvo.Tickets.Branding.BrandingReader.LookAsync(db, clientId, cancellationToken).ConfigureAwait(false);
        var branding = look.Value;
        var host = clientId is { } client
            ? await db.TenantDomains.AsNoTracking().Where(d => d.ClientId == client && d.Status == Data.Branding.DomainStatus.Verified).OrderBy(d => d.VerifiedAt)
                .Select(d => d.Host).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null;
        var hasLogo = await Zelvo.Tickets.Branding.BrandingReader.ImageAsync(db, branding, Data.Branding.BrandingSlot.LogoLight, cancellationToken).ConfigureAwait(false) is not null;
        return _defaults[clientId ?? Guid.Empty] = new(language, calendar, digits, TimeZone(zone), new TenantLetterhead(look.NameOr(tenant.Name), tenant.Slug)
        {
            Accent = branding.LightColour,
            ProductName = branding.ProductName,
            HasLogo = hasLogo,
        }, host is null ? options.WebUrl : new Uri($"https://{host}/"));
    }

    private static TimeZoneInfo TimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private sealed record TenantDefaults(string Language, CalendarSystem Calendar, DigitSystem Digits, TimeZoneInfo TimeZone, TenantLetterhead Letterhead, Uri Portal);
}
