using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zelvo.Licensing;

/// <summary>A text in English and Arabic of a connector package.</summary>
public sealed record ConnectorText(
    [property: JsonPropertyName("en")] string? En,
    [property: JsonPropertyName("ar")] string? Ar);

/// <summary>What a package reads or writes of one kind of Zelvo record.</summary>
/// <param name="Resource">The record kind, for example <c>incidents</c>, <c>requests</c>, <c>changes</c>, <c>users</c>, <c>cmdb</c>, <c>proactive</c>.</param>
/// <param name="Fields">The fields, for example <c>title</c>, <c>description</c>, <c>state</c>.</param>
public sealed record ConnectorDataUse(
    [property: JsonPropertyName("resource")] string Resource,
    [property: JsonPropertyName("fields")] IReadOnlyList<string> Fields);

/// <summary>A secret the package asks the administrator for (a credential or a script's secret), kept with <c>Zelvo.Secrets</c>.</summary>
public sealed record ConnectorSecret(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] ConnectorText Name,
    [property: JsonPropertyName("description")] ConnectorText? Description);

/// <summary>A setting that is not secret the administrator fills in (an address, a project key).</summary>
/// <param name="Key">Key, used as <c>{{settings.key}}</c> in the package's content.</param>
/// <param name="Name">Name.</param>
/// <param name="Description">What to enter.</param>
/// <param name="Kind"><c>url</c> (HTTPS address), <c>host</c> (a host name) or <c>text</c>.</param>
/// <param name="Required">Whether it must be filled in.</param>
public sealed record ConnectorSetting(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] ConnectorText Name,
    [property: JsonPropertyName("description")] ConnectorText? Description,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("required")] bool Required)
{
    /// <summary>
    /// A <c>url</c> or <c>host</c> of the customer's own (an automation platform in their network, task R3), so no
    /// host can be declared for it: the administrator approves the package with this setting and names the host
    /// when configuring it. The outgoing-request policy applies as everywhere.
    /// </summary>
    [JsonPropertyName("ownHost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OwnHost { get; init; }
}

/// <summary>
/// A runbook the package brings (module 29, task R3): what its steps use, the hosts they reach, the Zelvo
/// permissions its scripts act with and the risk it proposes. It is installed as a draft and runs only once
/// a person approved it.
/// </summary>
public sealed record ConnectorRunbookUse
{
    /// <summary>The runbook's key.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    /// <summary>Its steps in order: <c>automation:connector/operation</c>, <c>connector:connector/operation</c>, <c>script:key</c>, <c>check</c>, <c>wait</c>, <c>confirm</c>; <c>rollback:…</c> after the step it undoes.</summary>
    [JsonPropertyName("steps")] public IReadOnlyList<string> Steps { get; init; } = [];

    /// <summary>Hosts the steps reach, or <c>{{settings.key}}</c> for an address the administrator names.</summary>
    [JsonPropertyName("hosts")] public IReadOnlyList<string> Hosts { get; init; } = [];

    /// <summary>Zelvo permissions its scripts act with.</summary>
    [JsonPropertyName("permissions")] public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>The risk level it proposes (<c>Low</c>, <c>Medium</c> or <c>High</c>); the approver sets it.</summary>
    [JsonPropertyName("risk")] public string Risk { get; init; } = "Medium";

    /// <summary>Its runs change systems, so each is recorded as a standard change.</summary>
    [JsonPropertyName("changesSystems")] public bool ChangesSystems { get; init; }
}

/// <summary>
/// What a connector package declares it reads and writes (module 27; product owner decision 20):
/// the Zelvo permissions its scripts act with, the records and fields it reads and writes, the
/// outside hosts it calls (exact names or <c>*.domain</c>), the secrets and settings it asks for,
/// the scripts it runs and the workflow actions it offers. The administrator approves this
/// declaration before anything is installed; Zelvo refuses a package whose content needs more
/// than it declares.
/// </summary>
public sealed record ConnectorDeclaration
{
    [JsonPropertyName("permissions")] public IReadOnlyList<string> Permissions { get; init; } = [];

    [JsonPropertyName("reads")] public IReadOnlyList<ConnectorDataUse> Reads { get; init; } = [];

    [JsonPropertyName("writes")] public IReadOnlyList<ConnectorDataUse> Writes { get; init; } = [];

    [JsonPropertyName("hosts")] public IReadOnlyList<string> Hosts { get; init; } = [];

    [JsonPropertyName("secrets")] public IReadOnlyList<ConnectorSecret> Secrets { get; init; } = [];

    [JsonPropertyName("settings")] public IReadOnlyList<ConnectorSetting> Settings { get; init; } = [];

    [JsonPropertyName("scripts")] public IReadOnlyList<string> Scripts { get; init; } = [];

    [JsonPropertyName("actions")] public IReadOnlyList<string> Actions { get; init; } = [];

    [JsonPropertyName("runbooks")] public IReadOnlyList<ConnectorRunbookUse> Runbooks { get; init; } = [];
}

/// <summary>
/// The manifest of a connector package (<c>zelvo-jira-1.0.0.connector</c>, module 27): its key,
/// version, publisher, bilingual name and description, the oldest Zelvo version it needs, the
/// declaration, the content file and every file with its SHA-256. Signed with a vendor key from
/// <c>vendor-keys.json</c> in F4's signed format; the hashes tie every file to the signature.
/// </summary>
public sealed record ConnectorPackageManifest
{
    public const string CurrentFormat = "zelvo-connector/1";

    /// <summary>The content file inside the package.</summary>
    public const string ContentPath = "content.json";

    [JsonPropertyName("format")] public string Format { get; init; } = CurrentFormat;

    [JsonPropertyName("product")] public string Product { get; init; } = "zelvo";

    /// <summary>The package's key, the same in every version (lower-case letters, digits and hyphens).</summary>
    [JsonPropertyName("key")] public required string Key { get; init; }

    /// <summary>Its version (major.minor.patch).</summary>
    [JsonPropertyName("version")] public required string Version { get; init; }

    /// <summary>Who made it; Zelvo for the packages of Phase 3 (decision 20).</summary>
    [JsonPropertyName("publisher")] public string Publisher { get; init; } = "Zelvo";

    [JsonPropertyName("name")] public required ConnectorText Name { get; init; }

    [JsonPropertyName("description")] public ConnectorText? Description { get; init; }

    /// <summary>The oldest Zelvo version it works with.</summary>
    [JsonPropertyName("requiresZelvo")] public string? RequiresZelvo { get; init; }

    [JsonPropertyName("declaration")] public ConnectorDeclaration Declaration { get; init; } = new();

    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("files")] public IReadOnlyList<UpdatePackageFile> Files { get; init; } = [];

    [JsonIgnore] public Version? ParsedVersion => System.Version.TryParse(Version, out var v) ? UpdatePackageManifest.Normalize(v) : null;

    [JsonIgnore] public Version? ParsedRequiresZelvo => System.Version.TryParse(RequiresZelvo, out var v) ? UpdatePackageManifest.Normalize(v) : null;

    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
}

/// <summary>Why a connector package was refused (<c>connector-…</c> problem codes).</summary>
public static class ConnectorPackageProblems
{
    public const string FormatInvalid = "connector-format-invalid";
    public const string SignatureInvalid = "connector-signature-invalid";
    public const string UnknownKey = "connector-unknown-key";
    public const string FileMismatch = "connector-file-mismatch";
    public const string ZelvoTooOld = "connector-zelvo-too-old";
    public const string TooLarge = "connector-too-large";
}

/// <summary>A read and checked connector package: its manifest, its content and the text of its other files (scripts).</summary>
/// <param name="Manifest">The manifest, when its signature is ours.</param>
/// <param name="Sha256">SHA-256 of the whole file.</param>
/// <param name="Content">The content file (JSON), when the files matched.</param>
/// <param name="Files">The other files by path, as text.</param>
/// <param name="Problem">Why it was refused; null when every check passed.</param>
/// <param name="Reason">The same in words.</param>
public sealed record ConnectorPackageCheck(
    ConnectorPackageManifest? Manifest, string Sha256, string? Content, IReadOnlyDictionary<string, string> Files, string? Problem, string? Reason)
{
    public bool Passed => Problem is null;
}

/// <summary>
/// Reads and checks a connector package (module 27) the way F4 checks update packages: our
/// signature on the manifest (a key of <c>vendor-keys.json</c> through <see cref="ILicenseService"/>),
/// every file against its hash with nothing unlisted, and the Zelvo version it needs. What the
/// content may do is checked against its declaration by the API.
/// </summary>
public static class ConnectorPackageReader
{
    /// <summary>The signed manifest's name inside the package.</summary>
    public const string ManifestEntry = "manifest.zelvo";

    /// <summary>Largest package (10 MiB); connector packages hold definitions and scripts only.</summary>
    public const long MaxBytes = 10L * 1024 * 1024;

    /// <summary>Largest single file inside (1 MiB).</summary>
    public const long MaxFileBytes = 1024 * 1024;

    public static async Task<ConnectorPackageCheck> CheckAsync(string path, ILicenseService license, Version installed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(license);
        ArgumentNullException.ThrowIfNull(installed);
        var empty = new Dictionary<string, string>(StringComparer.Ordinal);
        string sha;
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            if (stream.Length > MaxBytes)
            {
                return new(null, string.Empty, null, empty, ConnectorPackageProblems.TooLarge, "Connector packages are at most 10 MB.");
            }

            sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        ConnectorPackageCheck Fail(string problem, string reason, ConnectorPackageManifest? manifest = null) => new(manifest, sha, null, empty, problem, reason);
        ZipArchive archive;
        try
        {
            archive = await ZipFile.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            return Fail(ConnectorPackageProblems.FormatInvalid, "The file is not a Zelvo connector package.");
        }

        await using (archive.ConfigureAwait(false))
        {
            var manifestEntry = archive.GetEntry(ManifestEntry);
            if (manifestEntry is null || manifestEntry.Length > SignedFile.MaxBytes)
            {
                return Fail(ConnectorPackageProblems.FormatInvalid, "The package has no Zelvo manifest.");
            }

            var signed = SignedFile.Parse(await ReadAsync(manifestEntry, cancellationToken).ConfigureAwait(false));
            if (signed is null || signed.Type != SignedFileTypes.ConnectorManifest)
            {
                return Fail(ConnectorPackageProblems.FormatInvalid, "The package's manifest is not in Zelvo's connector format.");
            }

            var payload = signed.PayloadBytes()!;
            if (!license.VerifyVendorSignature(SignedFile.SigningInput(signed.Type, payload), signed.KeyId, signed.SignatureBytes()!))
            {
                return license is LicenseService { } service && !service.TrustsKey(signed.KeyId)
                    ? Fail(ConnectorPackageProblems.UnknownKey, $"The package is signed with key '{signed.KeyId}', which this installation does not trust.")
                    : Fail(ConnectorPackageProblems.SignatureInvalid, "The package's signature is not valid: it was changed or was not issued by Zelvo.");
            }

            ConnectorPackageManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ConnectorPackageManifest>(payload, ConnectorPackageManifest.Json);
            }
            catch (JsonException)
            {
                manifest = null;
            }

            if (manifest is not { Format: ConnectorPackageManifest.CurrentFormat, Product: "zelvo" } || manifest.ParsedVersion is null)
            {
                return Fail(ConnectorPackageProblems.FormatInvalid, "The package's manifest is not in Zelvo's connector format.");
            }

            var listed = manifest.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
            var entries = archive.Entries.Where(e => e.FullName != ManifestEntry && !e.FullName.EndsWith('/')).ToList();
            if (entries.Count != listed.Count || !listed.ContainsKey(ConnectorPackageManifest.ContentPath))
            {
                return Fail(ConnectorPackageProblems.FileMismatch, "The package's files do not match its signed manifest: it was changed or is incomplete.", manifest);
            }

            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (!SafePath(entry.FullName) || !listed.TryGetValue(entry.FullName, out var file) || file.Size != entry.Length || entry.Length > MaxFileBytes)
                {
                    return Fail(ConnectorPackageProblems.FileMismatch, "The package's files do not match its signed manifest: it was changed or is incomplete.", manifest);
                }

                var bytes = await ReadAsync(entry, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return Fail(ConnectorPackageProblems.FileMismatch, "A file in the package does not match its signed manifest: the package was changed.", manifest);
                }

                files[entry.FullName] = Encoding.UTF8.GetString(bytes);
            }

            if (manifest.ParsedRequiresZelvo is { } minimum && UpdatePackageManifest.Normalize(installed) < minimum)
            {
                return Fail(ConnectorPackageProblems.ZelvoTooOld, $"The package needs Zelvo {minimum.ToString(3)} or later.", manifest);
            }

            var content = files[ConnectorPackageManifest.ContentPath];
            files.Remove(ConnectorPackageManifest.ContentPath);
            return new ConnectorPackageCheck(manifest, sha, content, files, null, null);
        }
    }

    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    internal static bool SafePath(string path) =>
        path.Length is > 0 and <= 200 && !path.StartsWith('/') && !path.Contains('\\', StringComparison.Ordinal)
        && path.Split('/').All(part => part.Length > 0 && part != "." && part != "..")
        && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '-' or '_');
}

/// <summary>Builds and signs connector packages (the signing tool and tests only).</summary>
internal static class ConnectorPackageWriter
{
    /// <summary>Writes <paramref name="output"/> from <paramref name="contentDirectory"/> (<c>content.json</c> and, for example, <c>scripts/*.js</c>).</summary>
    public static async Task WriteAsync(ConnectorPackageManifest manifest, string contentDirectory, string output, string keyId, RSA key, CancellationToken cancellationToken)
    {
        var files = new List<UpdatePackageFile>();
        var root = Path.GetFullPath(contentDirectory);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative == "manifest.json")
            {
                continue;
            }

            if (!ConnectorPackageReader.SafePath(relative))
            {
                throw new InvalidOperationException($"{relative} is not a safe file name for a package.");
            }

            var bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
            files.Add(new UpdatePackageFile(relative, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length));
        }

        if (!files.Any(f => f.Path == ConnectorPackageManifest.ContentPath))
        {
            throw new InvalidOperationException($"{contentDirectory} has no {ConnectorPackageManifest.ContentPath}.");
        }

        var complete = manifest with { Files = files };
        var signed = SignedFile.Create(SignedFileTypes.ConnectorManifest, JsonSerializer.SerializeToUtf8Bytes(complete, ConnectorPackageManifest.Json), keyId, key);
        var target = File.Create(output);
        await using (target.ConfigureAwait(false))
        {
            using var zip = new ZipArchive(target, ZipArchiveMode.Create);
            var manifestEntry = zip.CreateEntry(ConnectorPackageReader.ManifestEntry, CompressionLevel.Optimal);
            var manifestStream = await manifestEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (manifestStream.ConfigureAwait(false))
            {
                await manifestStream.WriteAsync(signed.ToBytes(), cancellationToken).ConfigureAwait(false);
            }

            foreach (var file in files)
            {
                await zip.CreateEntryFromFileAsync(Path.Combine(root, file.Path), file.Path, CompressionLevel.Optimal, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
