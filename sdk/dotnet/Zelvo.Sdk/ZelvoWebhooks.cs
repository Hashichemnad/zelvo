using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Zelvo.Sdk;

/// <summary>
/// Checks Zelvo's outgoing webhooks (Standard Webhooks, standardwebhooks.com): the headers
/// <c>webhook-id</c>, <c>webhook-timestamp</c> and <c>webhook-signature</c> (<c>v1,</c> + base64 of
/// HMAC-SHA256 over <c>{id}.{timestamp}.{body}</c>, keyed with the bytes of the secret
/// <c>whsec_…</c>; during a rotation several signatures separated by spaces), within five minutes.
/// </summary>
public static class ZelvoWebhooks
{
    /// <summary>How old or new a timestamp may be.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Whether the delivery is from Zelvo: one signature matches <paramref name="secret"/> and the timestamp is recent.</summary>
    public static bool Verify(string secret, string? id, string? timestamp, string? signature, string body, TimeSpan? tolerance = null, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(signature)
            || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        var sent = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if ((now ?? DateTimeOffset.UtcNow) - sent > (tolerance ?? DefaultTolerance) || sent - (now ?? DateTimeOffset.UtcNow) > (tolerance ?? DefaultTolerance))
        {
            return false;
        }

        if (!secret.StartsWith("whsec_", StringComparison.Ordinal))
        {
            return false;
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(secret["whsec_".Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}"));
        foreach (var candidate in signature.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!candidate.StartsWith("v1,", StringComparison.Ordinal))
            {
                continue;
            }

            byte[] given;
            try
            {
                given = Convert.FromBase64String(candidate[3..]);
            }
            catch (FormatException)
            {
                continue;
            }

            if (CryptographicOperations.FixedTimeEquals(given, expected))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The same with the request's headers (any dictionary of header name to value).</summary>
    public static bool Verify(string secret, Func<string, string?> header, string body, TimeSpan? tolerance = null)
    {
        ArgumentNullException.ThrowIfNull(header);
        return Verify(secret, header("webhook-id"), header("webhook-timestamp"), header("webhook-signature"), body, tolerance);
    }
}
