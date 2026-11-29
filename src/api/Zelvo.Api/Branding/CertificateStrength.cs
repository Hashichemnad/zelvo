using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Zelvo.Api.Branding;

/// <summary>
/// Task M3 (ASVS V11.6.1): uploaded TLS certificates use approved key sizes, curves and signature
/// algorithms. Refused: RSA keys under 2048 bits, elliptic curves other than P-256 and P-384, other
/// key types (DSA, Ed25519 and the like), and certificates in the chain signed with MD2, MD5 or
/// SHA-1. Self-signed roots other than the certificate itself are not checked for their
/// signature: nobody verifies it.
/// </summary>
internal static class CertificateStrength
{
    /// <summary>Smallest RSA key accepted, in bits.</summary>
    public const int MinimumRsaBits = 2048;

    private static readonly HashSet<string> AllowedCurves = new(StringComparer.Ordinal)
    {
        "1.2.840.10045.3.1.7", // NIST P-256 (secp256r1)
        "1.3.132.0.34", // NIST P-384 (secp384r1)
    };

    private static readonly HashSet<string> WeakSignatures = new(StringComparer.Ordinal)
    {
        "1.2.840.113549.1.1.2", // md2WithRSAEncryption
        "1.2.840.113549.1.1.3", // md4WithRSAEncryption
        "1.2.840.113549.1.1.4", // md5WithRSAEncryption
        "1.2.840.113549.1.1.5", // sha1WithRSAEncryption
        "1.3.14.3.2.29", // sha1WithRSA (OIW)
        "1.2.840.10045.4.1", // ecdsa-with-SHA1
        "1.2.840.10040.4.3", // dsa-with-sha1
    };

    /// <summary>Why the key or a signature is too weak (a problem code), or null when it is fine.</summary>
    public static string? Check(X509Certificate2 leaf, string chainPem)
    {
        ArgumentNullException.ThrowIfNull(leaf);
        var keyProblem = CheckKey(leaf);
        if (keyProblem is not null)
        {
            return keyProblem;
        }

        var chain = new X509Certificate2Collection();
        try
        {
            chain.ImportFromPem(chainPem);
        }
        catch (CryptographicException)
        {
            // The leaf was read already; a chain that cannot be read further is left to the TLS client.
        }

        try
        {
            if (chain.Count == 0)
            {
                chain.Add(X509CertificateLoader.LoadCertificate(leaf.RawData));
            }

            foreach (var certificate in chain)
            {
                var isLeaf = certificate.RawData.AsSpan().SequenceEqual(leaf.RawData);
                var selfSigned = certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData);
                if ((isLeaf || !selfSigned) && certificate.SignatureAlgorithm.Value is { } oid && WeakSignatures.Contains(oid))
                {
                    return "certificate-weak-signature";
                }

                if (!isLeaf && CheckKey(certificate) is { } intermediate)
                {
                    return intermediate;
                }
            }
        }
        finally
        {
            foreach (var certificate in chain)
            {
                certificate.Dispose();
            }
        }

        return null;
    }

    private static string? CheckKey(X509Certificate2 certificate)
    {
        using (var rsa = certificate.GetRSAPublicKey())
        {
            if (rsa is not null)
            {
                return rsa.KeySize >= MinimumRsaBits ? null : "certificate-weak-key";
            }
        }

        using (var ecdsa = certificate.GetECDsaPublicKey())
        {
            if (ecdsa is not null)
            {
                var curve = ecdsa.ExportParameters(false).Curve;
                return curve.IsNamed && curve.Oid.Value is { } oid && AllowedCurves.Contains(oid) ? null : "certificate-weak-key";
            }
        }

        return "certificate-weak-key";
    }
}
