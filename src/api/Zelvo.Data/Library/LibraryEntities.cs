using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Library;

/// <summary>Where an imported connector package stands (module 27, task X3).</summary>
public enum LibraryPackageStatus
{
    /// <summary>Imported and checked; nothing of it is active until an administrator approves it.</summary>
    Pending,

    /// <summary>Approved and installed; the current version of its key.</summary>
    Installed,

    /// <summary>Installed before; a newer version replaced it.</summary>
    Superseded,

    /// <summary>Discarded without installing.</summary>
    Discarded,

    /// <summary>Installed, then removed: everything it made is switched off and kept.</summary>
    Removed,
}

/// <summary>
/// A connector package imported into the integration library (module 27, task X3; product owner
/// decision 20): its key and version, the signed manifest's declaration of what it reads and
/// writes, and its content. Approved by an administrator before anything is installed (K3's
/// approval flow), with a choice of keep or replace for what exists.
/// </summary>
public sealed class LibraryPackage : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Key"/>.</summary>
    public const int KeyMaxLength = 40;

    /// <summary>Maximum length of <see cref="FileName"/>.</summary>
    public const int FileNameMaxLength = 200;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The package's key, the same in every version.</summary>
    public required string Key { get; init; }

    /// <summary>Its version (major.minor.patch).</summary>
    public required string Version { get; init; }

    /// <summary>Who made it.</summary>
    public required string Publisher { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public required LocalizedText Name { get; init; }

    /// <summary>Description in English and Arabic.</summary>
    public LocalizedText Description { get; init; } = new(null, null);

    /// <summary>The vendor key that signed it.</summary>
    public string? SignedBy { get; init; }

    /// <summary>The file's name as imported.</summary>
    public string? FileName { get; init; }

    /// <summary>SHA-256 of the package file (hex).</summary>
    public required string Sha256 { get; init; }

    /// <summary>The signed manifest's declaration (JSON).</summary>
    public required string Declaration { get; init; }

    /// <summary>The content with its scripts' code (JSON).</summary>
    public required string Content { get; init; }

    /// <summary>Where it stands.</summary>
    public LibraryPackageStatus Status { get; set; } = LibraryPackageStatus.Pending;

    /// <summary>Who imported it.</summary>
    public Guid? ImportedById { get; init; }

    /// <summary>When it was imported.</summary>
    public DateTimeOffset ImportedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Who approved or discarded it.</summary>
    public Guid? DecidedById { get; set; }

    /// <summary>When it was approved or discarded.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>The administrator's choice for each item that already exists (JSON object, <c>keep</c> or <c>replace</c>).</summary>
    public string Choices { get; set; } = "{}";

    /// <summary>What the approval added, replaced and kept (JSON).</summary>
    public string Result { get; set; } = "{}";

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint RowVersion { get; init; }
}

/// <summary>Where an installed package of the library stands.</summary>
public enum LibraryInstallStatus
{
    /// <summary>Installed; its settings and secrets still need to be entered before it is switched on.</summary>
    NeedsConfiguration,

    /// <summary>Configured and switched on.</summary>
    Active,

    /// <summary>Removed: switched off, its data kept.</summary>
    Removed,
}

/// <summary>A package key installed in the tenant: its current version, its settings and whether it is on.</summary>
public sealed class LibraryInstall : ITenantOwned, IAuditedEntity
{
    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The package key.</summary>
    public required string Key { get; init; }

    /// <summary>The installed package version.</summary>
    public Guid PackageId { get; set; }

    /// <summary>Where it stands.</summary>
    public LibraryInstallStatus Status { get; set; } = LibraryInstallStatus.NeedsConfiguration;

    /// <summary>The settings that are not secret, as entered (JSON object).</summary>
    public string Settings { get; set; } = "{}";

    /// <summary>The secrets that were entered (names only; the values are kept with what uses them).</summary>
    public List<string> SecretsSet { get; set; } = [];

    /// <summary>Who configured it last.</summary>
    public Guid? ConfiguredById { get; set; }

    /// <summary>When it was configured last.</summary>
    public DateTimeOffset? ConfiguredAt { get; set; }

    /// <summary>When it was installed first.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>What a package item made.</summary>
public enum LibraryItemKind
{
    /// <summary>A REST connector (E7) whose operations workflow rules call.</summary>
    Connector,

    /// <summary>A monitoring source (E7, N1) with its alert format or email parsing rules.</summary>
    MonitoringSource,

    /// <summary>A form-field lookup: a data list (K3) filled from a connector operation (decision 21).</summary>
    Lookup,

    /// <summary>A script (X1), approved with the package.</summary>
    Script,

    /// <summary>A runbook (module 29, task R3), installed as a draft that still needs a dry run and an approval.</summary>
    Runbook,

    /// <summary>A CRM connector's status mapping (E7).</summary>
    CrmMapping,
}

/// <summary>An item an installed package made, so an upgrade replaces it and removing switches it off.</summary>
public sealed class LibraryItem : ITenantOwned
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The package key.</summary>
    public required string PackageKey { get; init; }

    /// <summary>What it is.</summary>
    public LibraryItemKind Kind { get; init; }

    /// <summary>The item's key in the package.</summary>
    public required string ItemKey { get; init; }

    /// <summary>What it made: a connector, monitoring source, data list or script id.</summary>
    public Guid EntityId { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
