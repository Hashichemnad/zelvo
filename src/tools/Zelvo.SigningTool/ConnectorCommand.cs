using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zelvo.Licensing;

namespace Zelvo.SigningTool;

/// <summary>
/// <c>zelvo-sign connector</c> (module 27, task X3): builds and signs a connector package from a
/// package source folder: <c>manifest.json</c> (key, version, names, the declaration),
/// <c>content.json</c> and any scripts. Every file is listed with its SHA-256 and the manifest is
/// signed with a vendor key, so any change to the package breaks the signature.
/// </summary>
internal static partial class ConnectorCommand
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync(Options options, TextWriter output, Func<string, string?> passphrase,
        Func<Options, Func<string, string?>, Task<(string KeyId, RSA Key)>> loadKey)
    {
        var directory = options.Required("dir");
        var outPath = options.Get("out");
        var manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new ToolException($"{manifestPath} does not exist; a package source has manifest.json and content.json.");
        }

        if (!File.Exists(Path.Combine(directory, ConnectorPackageManifest.ContentPath)))
        {
            throw new ToolException($"{directory} has no {ConnectorPackageManifest.ContentPath}.");
        }

        ConnectorPackageManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ConnectorPackageManifest>(await File.ReadAllBytesAsync(manifestPath).ConfigureAwait(false), Json);
        }
        catch (JsonException ex)
        {
            throw new ToolException($"{manifestPath} is not a connector package manifest: {ex.Message}");
        }

        if (manifest is null || !KeyPattern().IsMatch(manifest.Key) || manifest.ParsedVersion is null)
        {
            throw new ToolException("The manifest needs a key (lower-case letters, digits and hyphens) and a version such as 1.0.0.");
        }

        outPath ??= $"zelvo-{manifest.Key}-{manifest.ParsedVersion.ToString(3)}.connector";
        var (keyId, key) = await loadKey(options, passphrase).ConfigureAwait(false);
        using (key)
        {
            await ConnectorPackageWriter.WriteAsync(manifest with { CreatedAt = DateTimeOffset.UtcNow }, directory, outPath, keyId, key, CancellationToken.None).ConfigureAwait(false);
        }

        output.WriteLine($"Connector package {manifest.Key} {manifest.ParsedVersion.ToString(3)} written to {outPath}, signed with key {keyId}.");
        return 0;
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$")]
    private static partial Regex KeyPattern();
}
