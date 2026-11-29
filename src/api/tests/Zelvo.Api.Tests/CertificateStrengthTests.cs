using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Zelvo.Api.Branding;
using CertificateRequest = System.Security.Cryptography.X509Certificates.CertificateRequest;

namespace Zelvo.Api.Tests;

/// <summary>Task M3 (ASVS V11.6.1): key sizes, curves and signatures of uploaded certificates.</summary>
public sealed class CertificateStrengthTests
{
    /// <summary>Signs with SHA-1, which .NET's own generator no longer offers.</summary>
    private sealed class Sha1RsaGenerator(RSA key) : X509SignatureGenerator
    {
        public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm) =>
            [0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x05, 0x05, 0x00];

        public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm) =>
            key.SignData(data, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);

        protected override PublicKey BuildPublicKey() => CreateForRSA(key, RSASignaturePadding.Pkcs1).PublicKey;
    }

    private static X509Certificate2 Sha1SelfSigned(RSA key, string subject) =>
        new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .Create(new X500DistinguishedName(subject), new Sha1RsaGenerator(key), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), new byte[] { 9, 8, 7 });

    private static X509Certificate2 SelfSigned(AsymmetricAlgorithm key, HashAlgorithmName hash)
    {
        var request = key switch
        {
            RSA rsa => new CertificateRequest("CN=portal.example.test", rsa, hash, RSASignaturePadding.Pkcs1),
            ECDsa ecdsa => new CertificateRequest("CN=portal.example.test", ecdsa, hash),
            _ => throw new ArgumentException("unsupported key", nameof(key)),
        };
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static string? Check(X509Certificate2 certificate, string? chain = null) =>
        CertificateStrength.Check(certificate, chain ?? certificate.ExportCertificatePem());

    [Fact]
    public void Strong_rsa_and_ec_keys_with_sha256_or_better_are_accepted()
    {
        using var rsa2048 = RSA.Create(2048);
        using var rsa3072 = RSA.Create(3072);
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var a = SelfSigned(rsa2048, HashAlgorithmName.SHA256);
        using var b = SelfSigned(rsa3072, HashAlgorithmName.SHA384);
        using var c = SelfSigned(p256, HashAlgorithmName.SHA256);
        using var d = SelfSigned(p384, HashAlgorithmName.SHA384);
        Assert.Null(Check(a));
        Assert.Null(Check(b));
        Assert.Null(Check(c));
        Assert.Null(Check(d));
    }

    [Fact]
    public void Small_rsa_keys_and_other_curves_are_refused()
    {
        using var rsa1024 = RSA.Create(1024);
        using var p521 = ECDsa.Create(ECCurve.NamedCurves.nistP521);
        using var small = SelfSigned(rsa1024, HashAlgorithmName.SHA256);
        using var curve = SelfSigned(p521, HashAlgorithmName.SHA512);
        Assert.Equal("certificate-weak-key", Check(small));
        Assert.Equal("certificate-weak-key", Check(curve));
    }

    [Fact]
    public void Sha1_signatures_are_refused_also_on_intermediates()
    {
        using var rsa = RSA.Create(2048);
        using var sha1 = Sha1SelfSigned(rsa, "CN=portal.example.test");
        Assert.Equal("certificate-weak-signature", Check(sha1));

        // A leaf signed properly by an intermediate that its root signed with SHA-1.
        using var rootKey = RSA.Create(2048);
        using var root = SelfSigned(rootKey, HashAlgorithmName.SHA256);
        using var intermediateKey = RSA.Create(2048);
        var intermediateRequest = new CertificateRequest("CN=Intermediate", intermediateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        intermediateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var intermediatePublic = intermediateRequest.Create(new X500DistinguishedName("CN=portal.example.test"),
            new Sha1RsaGenerator(rootKey), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(60), new byte[] { 1, 2, 3 });
        using var intermediate = intermediatePublic.CopyWithPrivateKey(intermediateKey);
        using var leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest("CN=www.example.test", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var leaf = leafRequest.Create(intermediate, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), new byte[] { 4, 5, 6 });

        Assert.Null(Check(leaf, leaf.ExportCertificatePem()));
        Assert.Equal("certificate-weak-signature", Check(leaf, leaf.ExportCertificatePem() + "\n" + intermediate.ExportCertificatePem() + "\n" + root.ExportCertificatePem()));
    }
}
