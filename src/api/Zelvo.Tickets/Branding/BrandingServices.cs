using System.Globalization;
using System.Text.RegularExpressions;
using DnsClient;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Branding;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;

namespace Zelvo.Tickets.Branding;

/// <summary>An image of the branding, ready to serve or embed.</summary>
/// <param name="Id">The attachment.</param>
/// <param name="ContentType">Its type (PNG, JPEG, WebP or ICO).</param>
/// <param name="Content">Its bytes.</param>
/// <param name="Sha256">Its hash, for caching.</param>
public sealed record BrandingImage(Guid Id, string ContentType, byte[] Content, string Sha256);

/// <summary>A published look and whose it is.</summary>
/// <param name="Value">The look.</param>
/// <param name="ClientName">The client's name when the look is its own; null for the organisation's.</param>
/// <param name="PublishedAt">When it was published; null for Zelvo's default look.</param>
public sealed record BrandingLook(BrandingValue Value, LocalizedText? ClientName, DateTimeOffset? PublishedAt)
{
    /// <summary>The name to show: the client's, else <paramref name="organisation"/>'s.</summary>
    public LocalizedText NameOr(LocalizedText organisation) => ClientName is { HasAnyValue: true } own ? own : organisation;
}

/// <summary>Reads the current tenant's branding (module 11). Row-level security limits it to the tenant.</summary>
public static class BrandingReader
{
    /// <summary>The published branding, or Zelvo's default look. Task T2: of <paramref name="clientId"/> when it published its own.</summary>
    public static async Task<BrandingValue> PublishedAsync(ZelvoDbContext db, CancellationToken cancellationToken, Guid? clientId = null) =>
        (await LookAsync(db, clientId, cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>
    /// Task T2: the look for <paramref name="clientId"/>'s people: its own once published, under its
    /// own name, else the organisation's.
    /// </summary>
    public static async Task<BrandingLook> LookAsync(ZelvoDbContext db, Guid? clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (clientId is { } client
            && await db.ClientBrandings.AsNoTracking().Where(b => b.ClientId == client && b.Published != null).Select(b => new { b.Published, b.PublishedAt })
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } own)
        {
            var name = await db.Clients.AsNoTracking().Where(c => c.Id == client).Select(c => c.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            return new BrandingLook(BrandingValue.Read(own.Published), name, own.PublishedAt);
        }

        var row = await db.TenantBrandings.AsNoTracking().Select(b => new { b.Published, b.PublishedAt }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return new BrandingLook(BrandingValue.Read(row?.Published), null, row?.PublishedAt);
    }

    /// <summary>The image of <paramref name="slot"/> in <paramref name="branding"/>, when it was scanned clean.</summary>
    public static async Task<BrandingImage?> ImageAsync(ZelvoDbContext db, BrandingValue branding, BrandingSlot slot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(branding);
        if (!branding.Images.TryGetValue(slot, out var id))
        {
            return null;
        }

        var attachment = await db.TicketAttachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == id && a.BrandingSlot == slot && a.ScanStatus == AttachmentScanStatus.Clean, cancellationToken).ConfigureAwait(false);
        if (attachment is null)
        {
            return null;
        }

        var content = await db.TicketAttachmentContents.AsNoTracking().Where(c => c.AttachmentId == id).Select(c => c.Content)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return content is null ? null : new BrandingImage(id, attachment.ContentType, content, attachment.Sha256);
    }
}

/// <summary>Host names of custom domains and sender domains.</summary>
public static partial class HostNames
{
    /// <summary>The host in lower case without a trailing dot, or null when it is not a public DNS name of two or more labels.</summary>
    public static string? Normalize(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var value = host.Trim().TrimEnd('.').ToLowerInvariant();
        try
        {
            // International names (for example Arabic domains) become their ASCII (punycode) form.
            value = new IdnMapping().GetAscii(value);
        }
        catch (ArgumentException)
        {
            return null;
        }

        return value.Length <= TenantDomain.HostMaxLength && HostPattern().IsMatch(value) && !value.EndsWith(".local", StringComparison.Ordinal)
            && !value.EndsWith(".internal", StringComparison.Ordinal) && !value.EndsWith(".localhost", StringComparison.Ordinal)
            ? value
            : null;
    }

    [GeneratedRegex("^(?=.{1,253}$)[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$")]
    private static partial Regex HostPattern();
}

/// <summary>DNS lookups for the guided checks (custom domains, SPF, DKIM, DMARC). Tests replace it.</summary>
public interface IDnsLookup
{
    /// <summary>The TXT records of <paramref name="name"/> (each record's strings joined); empty when there are none.</summary>
    Task<IReadOnlyList<string>> TxtAsync(string name, CancellationToken cancellationToken);
}

/// <summary>DNS through the installation's resolvers with DnsClient (Apache 2.0); no cache, so a check sees changes at once.</summary>
public sealed class SystemDnsLookup : IDnsLookup
{
    private readonly LookupClient _client = new(new LookupClientOptions { UseCache = false, Timeout = TimeSpan.FromSeconds(5), Retries = 1 });

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> TxtAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _client.QueryAsync(name, QueryType.TXT, cancellationToken: cancellationToken).ConfigureAwait(false);
            return [.. result.Answers.TxtRecords().Select(r => string.Concat(r.Text))];
        }
        catch (DnsResponseException)
        {
            return [];
        }
    }
}
