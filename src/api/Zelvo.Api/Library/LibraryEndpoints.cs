using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Installation;
using Zelvo.Api.Integrations;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Apps;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Library;
using Zelvo.Data.Localization;
using Zelvo.Licensing;

namespace Zelvo.Api.Library;

/// <summary>
/// Settings → Integrations → Library (module 27, task X3; product owner decision 20): signed
/// connector packages imported by upload or from the updates inbox, checked (signature, files, the
/// Zelvo version they need, module 27 in the license, their content against their declaration),
/// previewed with the declaration of what they read and write, and approved by an administrator
/// before anything is installed (keep or replace for what exists); then configured with their
/// settings and secrets, upgraded (a declaration asking for more is approved again) and removed
/// (switched off, data kept). Every step is audited. Needs <c>integrations.manage</c>, which an
/// integration never holds.
/// </summary>
internal static class LibraryEndpoints
{
    public static RouteGroupBuilder MapLibraryEndpoints(this RouteGroupBuilder group)
    {
        var library = group.MapGroup("/library").WithTags("Integration library").RequireTenant();
        library.MapGet("/", ListAsync).WithName("GetIntegrationLibrary")
            .WithSummary("Installed connector packages with their status, packages waiting for approval, and .connector files in the updates inbox. Needs integrations.manage.")
            .RequirePermission(Permissions.IntegrationsManage).Produces<LibraryResponse>();
        library.MapPost("/imports", UploadAsync).WithName("UploadConnectorPackage")
            .WithSummary("Upload a signed connector package (.connector, multipart field 'file', at most 10 MB). Checked: a vendor key's signature, every file against the manifest, the Zelvo version it needs, its content against its declaration. Kept for approval; nothing is active yet. Refused packages answer 422 with the reason or problems. Needs integrations.manage; audited either way.")
            .RequirePermission(Permissions.IntegrationsManage).DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data").Produces<LibraryPreview>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        library.MapPost("/inbox/{fileName}/import", ImportFromInboxAsync).WithName("ImportConnectorPackageFromInbox")
            .WithSummary("Import a connector package the operator copied into the updates inbox, with the same checks as an upload. Needs integrations.manage; audited.")
            .RequirePermission(Permissions.IntegrationsManage).Produces<LibraryPreview>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        library.MapGet("/imports/{id:guid}", PreviewAsync).WithName("PreviewConnectorPackage")
            .WithSummary("A package's preview: its declaration (permissions, records and fields read and written, hosts, secrets, settings, scripts, workflow actions), what a newer version asks for that the installed one did not, each item and whether it exists (keep or replace), and its problems. Needs integrations.manage.")
            .RequirePermission(Permissions.IntegrationsManage).Produces<LibraryPreview>();
        library.MapPost("/imports/{id:guid}/approve", ApproveAsync).WithName("ApproveConnectorPackage")
            .WithSummary("Approve a waiting package: checked again; refused while it has problems (422 package-invalid) or while an item that exists has no choice (422 choices-required). Installs it in one transaction; nothing is switched on before it is configured (unless an upgrade asks for nothing new). Needs integrations.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.IntegrationsManage).Produces<LibraryInstallResponse>().ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        library.MapPost("/imports/{id:guid}/discard", DiscardAsync).WithName("DiscardConnectorPackage")
            .WithSummary("Discard a waiting package; nothing changes. Needs integrations.manage; audited.")
            .RequirePermission(Permissions.IntegrationsManage).Produces(StatusCodes.Status204NoContent);
        library.MapGet("/installs/{key}", GetInstallAsync).WithName("GetConnectorInstall")
            .WithSummary("An installed package: its version, declaration, the settings entered, which secrets are set (never their values) and what it made (connectors, monitoring sources, lookups, scripts) with whether each is on. Needs integrations.manage.")
            .RequirePermission(Permissions.IntegrationsManage).Produces<LibraryInstallResponse>();
        library.MapPut("/installs/{key}/configuration", ConfigureAsync).WithName("ConfigureConnectorInstall")
            .WithSummary("Enter a package's settings and secrets (secrets once; send them again to change them). Every address is checked against the package's declared hosts and the outgoing-request policy; secrets are encrypted with the tenant's key and never returned. Switches the package on; new monitoring sources' webhook tokens are shown once. Needs integrations.manage; audited without the values.")
            .RequirePerson().RequirePermission(Permissions.IntegrationsManage).Produces<LibraryConfigured>().ProducesValidationProblem();
        library.MapDelete("/installs/{key}", RemoveAsync).WithName("RemoveConnectorInstall")
            .WithSummary("Remove a package: its connectors, monitoring sources and scripts are switched off and kept with their data; lookups keep their items. Needs integrations.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.IntegrationsManage).Produces<LibraryInstallResponse>();

        // Decision 21: form-field lookups from any E7 REST connector too.
        var lists = group.MapGroup("/data-lists").WithTags("Integration library").RequireTenant();
        lists.MapPut("/{id:guid}/lookup", SetLookupAsync).WithName("SetDataListLookup")
            .WithSummary("Fill a data list from a GET operation of a REST connector (a form-field lookup): the paths of the list, each item's value and its English and Arabic labels, and the minutes to keep the items (5–1,440); clear=true makes it a list kept by hand again. Read at once. Needs apps.manage; audited.")
            .RequirePermission(Permissions.AppsManage).Produces<LookupResponse>().ProducesValidationProblem();
        lists.MapPost("/{id:guid}/lookup/refresh", RefreshLookupAsync).WithName("RefreshDataListLookup")
            .WithSummary("Read a lookup's items again now. Needs apps.manage; audited.")
            .RequirePermission(Permissions.AppsManage).Produces<LookupResponse>();
        return group;
    }

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, IOptions<UpdateOptions> options, CancellationToken cancellationToken)
    {
        var installs = await db.LibraryInstalls.AsNoTracking().OrderBy(i => i.Key).ToListAsync(cancellationToken);
        var packageIds = installs.Select(i => i.PackageId).ToList();
        var packages = await db.LibraryPackages.AsNoTracking().Where(p => packageIds.Contains(p.Id) || p.Status == LibraryPackageStatus.Pending)
            .OrderByDescending(p => p.ImportedAt).ToListAsync(cancellationToken);
        var inbox = Directory.Exists(options.Value.InboxDirectory)
            ? Directory.EnumerateFiles(options.Value.InboxDirectory, "*.connector").Select(f => new FileInfo(f))
                .Select(f => new LibraryInboxFile(f.Name, f.Length, f.LastWriteTimeUtc)).OrderBy(f => f.FileName, StringComparer.Ordinal).ToList()
            : [];
        return TypedResults.Ok(new LibraryResponse(
            [.. installs.Select(i => packages.FirstOrDefault(p => p.Id == i.PackageId) is { } p ? new LibraryInstallSummary(i.Key, p.Version, LocalizedTextDto.From(p.Name), p.Publisher, i.Status, i.ConfiguredAt, i.UpdatedAt) : null)
                .OfType<LibraryInstallSummary>()],
            [.. packages.Where(p => p.Status == LibraryPackageStatus.Pending).Select(PackageSummary.From)], inbox, ConnectorPackageReader.MaxBytes));
    }

    internal static async Task<IResult> UploadAsync(
        HttpRequest http, ZelvoDbContext db, ILicenseService license, IOptions<UpdateOptions> options, InstalledVersionProvider installed, CurrentUser user,
        LibraryInstaller installer, IAuditLog audit, CancellationToken cancellationToken)
    {
        var boundary = MediaTypeHeaderValue.TryParse(http.ContentType, out var type) && type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            ? HeaderUtilities.RemoveQuotes(type.Boundary).Value : null;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 200)
        {
            return UserEndpoints.Validation("file", "Send the package as multipart form data in the field 'file'.");
        }

        Directory.CreateDirectory(options.Value.PackagesDirectory);
        var path = Path.Combine(options.Value.PackagesDirectory, $"{Guid.CreateVersion7():N}.connector");
        string? fileName = null;
        try
        {
            var reader = new MultipartReader(boundary, http.Body);
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) || !disposition.IsFileDisposition() || disposition.Name.Value != "file")
                {
                    continue;
                }

                fileName = Path.GetFileName(HeaderUtilities.RemoveQuotes(disposition.FileName.HasValue ? disposition.FileName : disposition.FileNameStar).Value) ?? "package.connector";
                await using var target = File.Create(path);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await section.Body.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > ConnectorPackageReader.MaxBytes)
                    {
                        target.Close();
                        File.Delete(path);
                        return ApiProblem.Create(StatusCodes.Status413PayloadTooLarge, ConnectorPackageProblems.TooLarge, "Connector packages are at most 10 MB.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                break;
            }

            return fileName is null
                ? UserEndpoints.Validation("file", "Send the package in the field 'file'.")
                : await ImportAsync(path, fileName, db, license, installed, user, installer, audit, cancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static async Task<IResult> ImportFromInboxAsync(
        string fileName, ZelvoDbContext db, ILicenseService license, IOptions<UpdateOptions> options, InstalledVersionProvider installed, CurrentUser user,
        LibraryInstaller installer, IAuditLog audit, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(fileName);
        var path = Path.Combine(options.Value.InboxDirectory, name);
        if (name != fileName || !name.EndsWith(".connector", StringComparison.Ordinal) || !File.Exists(path))
        {
            return FormsCommon.NotFound("inbox-file");
        }

        return await ImportAsync(path, name, db, license, installed, user, installer, audit, cancellationToken);
    }

    private static async Task<IResult> ImportAsync(
        string path, string fileName, ZelvoDbContext db, ILicenseService license, InstalledVersionProvider installed, CurrentUser user, LibraryInstaller installer,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var check = await ConnectorPackageReader.CheckAsync(path, license, installed.Current, cancellationToken);
        var refused = new Dictionary<string, object?>(StringComparer.Ordinal) { ["fileName"] = fileName, ["sha256"] = check.Sha256, ["key"] = check.Manifest?.Key, ["version"] = check.Manifest?.Version };
        if (!check.Passed)
        {
            await audit.RecordAsync(AuditCategory.Admin, "library.import.refused", "library_package", null, new Dictionary<string, object?>(refused) { ["reason"] = check.Problem }, cancellationToken);
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, check.Problem!, check.Reason!);
        }

        var manifest = check.Manifest!;
        var (content, problems) = LibraryInstaller.Read(check);
        if (content is null || problems.Count > 0)
        {
            await audit.RecordAsync(AuditCategory.Admin, "library.import.refused", "library_package", null,
                new Dictionary<string, object?>(refused) { ["reason"] = "package-invalid", ["problems"] = problems.Count }, cancellationToken);
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "package-invalid", "The package needs more than it declares, or its content is not valid.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["problems"] = problems });
        }

        // A newer version than the one installed (any version once removed).
        var install = await db.LibraryInstalls.AsNoTracking().SingleOrDefaultAsync(i => i.Key == manifest.Key, cancellationToken);
        if (install is { Status: not LibraryInstallStatus.Removed }
            && await db.LibraryPackages.AsNoTracking().Where(p => p.Id == install.PackageId).Select(p => p.Version).SingleAsync(cancellationToken) is var current
            && Version.TryParse(current, out var installedVersion) && manifest.ParsedVersion! <= UpdatePackageManifest.Normalize(installedVersion))
        {
            await audit.RecordAsync(AuditCategory.Admin, "library.import.refused", "library_package", null, new Dictionary<string, object?>(refused) { ["reason"] = "package-not-newer" }, cancellationToken);
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "package-not-newer", $"Version {current} of {manifest.Key} is installed; import a newer one.");
        }

        var package = new LibraryPackage
        {
            Key = manifest.Key,
            Version = manifest.ParsedVersion!.ToString(3),
            Publisher = manifest.Publisher.Length <= 100 ? manifest.Publisher : manifest.Publisher[..100],
            Name = new LocalizedText(Cut(manifest.Name.En, 200), Cut(manifest.Name.Ar, 200)),
            Description = new LocalizedText(Cut(manifest.Description?.En, 2000), Cut(manifest.Description?.Ar, 2000)),
            FileName = fileName.Length <= LibraryPackage.FileNameMaxLength ? fileName : fileName[..LibraryPackage.FileNameMaxLength],
            Sha256 = check.Sha256,
            Declaration = JsonSerializer.Serialize(manifest.Declaration, LibraryContent.Json),
            Content = content.Write(),
            ImportedById = user.Account?.Id,
        };
        db.LibraryPackages.Add(package);
        audit.Add(AuditCategory.Admin, "library.imported", "library_package", package.Id.ToString(), refused);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/library/imports/{package.Id}", await PreviewOfAsync(db, installer, package, cancellationToken));
    }

    internal static async Task<IResult> PreviewAsync(Guid id, ZelvoDbContext db, LibraryInstaller installer, CancellationToken cancellationToken) =>
        await db.LibraryPackages.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken) is { } package
            ? TypedResults.Ok(await PreviewOfAsync(db, installer, package, cancellationToken))
            : FormsCommon.NotFound("library-package");

    internal static async Task<IResult> ApproveAsync(
        Guid id, ApproveLibraryPackageRequest? request, ZelvoDbContext db, CurrentUser user, LibraryInstaller installer, IAuditLog audit, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM library_packages WHERE id = {id} FOR UPDATE", cancellationToken);
        var package = await db.LibraryPackages.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (package is null)
        {
            return FormsCommon.NotFound("library-package");
        }

        if (package.Status != LibraryPackageStatus.Pending)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "package-decided", "The package was approved or discarded already.");
        }

        var content = LibraryContent.Read(package.Content)!;
        var manifest = new ConnectorPackageManifest { Key = package.Key, Version = package.Version, Name = new ConnectorText(package.Name.En, package.Name.Ar), Declaration = LibraryInstaller.ReadDeclaration(package.Declaration)! };
        var problems = LibraryChecks.Check(manifest, content);
        if (problems.Count > 0)
        {
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "package-invalid", "The package has problems; it cannot be approved.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["problems"] = problems });
        }

        var choices = request?.Choices ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var items = await installer.ItemsAsync(package.Key, content, cancellationToken);
        var missing = items.Where(i => i.Exists && !(choices.TryGetValue(i.Choice, out var c) && c is "keep" or "replace")).Select(i => i.Choice).ToList();
        if (missing.Count > 0)
        {
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "choices-required", "Choose keep or replace for everything that exists.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["choices"] = missing });
        }

        var now = DateTimeOffset.UtcNow;
        var result = await installer.InstallAsync(package, content, choices, user.Account!.Id, now, cancellationToken);
        package.DecidedById = user.Account.Id;
        package.DecidedAt = now;
        package.Choices = JsonSerializer.Serialize(choices.Where(c => items.Any(i => i.Choice == c.Key && i.Exists)).ToDictionary(c => c.Key, c => c.Value));
        package.Result = result.ToJsonString();
        audit.Add(AuditCategory.Admin, "library.approved", "library_package", package.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = package.Key, ["version"] = package.Version, ["added"] = ((System.Text.Json.Nodes.JsonArray)result["added"]!).Count,
            ["replaced"] = ((System.Text.Json.Nodes.JsonArray)result["replaced"]!).Count, ["kept"] = ((System.Text.Json.Nodes.JsonArray)result["kept"]!).Count,
            ["asksForMore"] = (bool)result["asksForMore"]!,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await InstallResponseAsync(db, package.Key, cancellationToken));
    }

    internal static async Task<IResult> DiscardAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var package = await db.LibraryPackages.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (package is null)
        {
            return FormsCommon.NotFound("library-package");
        }

        if (package.Status != LibraryPackageStatus.Pending)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "package-decided", "The package was approved or discarded already.");
        }

        package.Status = LibraryPackageStatus.Discarded;
        package.DecidedById = user.Account?.Id;
        package.DecidedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "library.discarded", "library_package", package.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = package.Key, ["version"] = package.Version });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> GetInstallAsync(string key, ZelvoDbContext db, CancellationToken cancellationToken) =>
        await InstallResponseAsync(db, key, cancellationToken) is { } response ? TypedResults.Ok(response) : FormsCommon.NotFound("library-install");

    internal static async Task<IResult> ConfigureAsync(
        string key, ConfigureLibraryRequest request, ZelvoDbContext db, LibraryInstaller installer, CancellationToken cancellationToken)
    {
        var install = await db.LibraryInstalls.SingleOrDefaultAsync(i => i.Key == key, cancellationToken);
        if (install is null)
        {
            return FormsCommon.NotFound("library-install");
        }

        if (install.Status == LibraryInstallStatus.Removed)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "install-removed", "The package was removed; import it again to use it.");
        }

        var (problems, tokens) = await installer.ConfigureAsync(install, request.Settings ?? new Dictionary<string, string>(StringComparer.Ordinal),
            request.Secrets ?? new Dictionary<string, string>(StringComparer.Ordinal), DateTimeOffset.UtcNow, cancellationToken);
        if (problems.Count > 0)
        {
            return TypedResults.ValidationProblem(problems.GroupBy(p => p.Path).ToDictionary(g => g.Key, g => g.Select(p => p.Message).ToArray()),
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "validation-failed", ["problems"] = problems });
        }

        return TypedResults.Ok(new LibraryConfigured((await InstallResponseAsync(db, key, cancellationToken))!, tokens));
    }

    internal static async Task<IResult> RemoveAsync(string key, ZelvoDbContext db, LibraryInstaller installer, IAuditLog audit, CancellationToken cancellationToken)
    {
        var install = await db.LibraryInstalls.SingleOrDefaultAsync(i => i.Key == key, cancellationToken);
        if (install is null)
        {
            return FormsCommon.NotFound("library-install");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await installer.RemoveAsync(install, DateTimeOffset.UtcNow, cancellationToken);
        audit.Add(AuditCategory.Admin, "library.removed", "library_install", install.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = key });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await InstallResponseAsync(db, key, cancellationToken));
    }

    internal static async Task<IResult> SetLookupAsync(Guid id, SetLookupRequest request, ZelvoDbContext db, FieldLookups lookups, IAuditLog audit, CancellationToken cancellationToken)
    {
        var list = await db.DataLists.SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return FormsCommon.NotFound("data-list");
        }

        if (request.Clear)
        {
            list.LookupConnectorId = null;
            list.LookupOperation = list.LookupItemsPath = list.LookupValuePath = list.LookupLabelPath = list.LookupLabelArPath = list.LookupError = null;
            list.LookupCacheMinutes = null;
            list.LookupRefreshedAt = null;
            audit.Add(AuditCategory.Change, "library.lookup.cleared", "data_list", list.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = list.Key });
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(LookupResponse.From(list, await db.DataListItems.CountAsync(i => i.DataListId == id && i.Active, cancellationToken)));
        }

        var connector = request.ConnectorId is { } connectorId ? await db.Connectors.AsNoTracking().SingleOrDefaultAsync(c => c.Id == connectorId && c.Kind == ConnectorKind.Rest, cancellationToken) : null;
        var operation = connector is null ? null : Zelvo.Connectors.ConnectorSettings.Read(connector.Settings).Rest?.Operations.FirstOrDefault(o => o.Key == request.Operation);
        if (operation is not { Method: "GET" })
        {
            return UserEndpoints.Validation("operation", "Choose a REST connector and one of its GET operations.");
        }

        if (string.IsNullOrWhiteSpace(request.ValuePath) || string.IsNullOrWhiteSpace(request.LabelPath) || request.CacheMinutes is < 5 or > 1440)
        {
            return UserEndpoints.Validation("valuePath", "Name the paths of each item's value and label, and keep the items 5 to 1,440 minutes.");
        }

        list.LookupConnectorId = connector!.Id;
        list.LookupOperation = operation.Key;
        list.LookupItemsPath = Cut(request.ItemsPath?.Trim(), 200);
        list.LookupValuePath = Cut(request.ValuePath.Trim(), 200);
        list.LookupLabelPath = Cut(request.LabelPath.Trim(), 200);
        list.LookupLabelArPath = Cut(request.LabelArPath?.Trim() is { Length: > 0 } ar ? ar : null, 200);
        list.LookupCacheMinutes = request.CacheMinutes;
        audit.Add(AuditCategory.Change, "library.lookup.set", "data_list", list.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = list.Key, ["connectorId"] = connector.Id, ["operation"] = operation.Key,
        });
        await db.SaveChangesAsync(cancellationToken);
        var refresh = await lookups.RefreshAsync(list, cancellationToken);
        return TypedResults.Ok(LookupResponse.From(list, refresh.Items));
    }

    internal static async Task<IResult> RefreshLookupAsync(Guid id, ZelvoDbContext db, FieldLookups lookups, CancellationToken cancellationToken)
    {
        var list = await db.DataLists.SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is not { LookupConnectorId: not null })
        {
            return FormsCommon.NotFound("lookup");
        }

        var refresh = await lookups.RefreshAsync(list, cancellationToken);
        return TypedResults.Ok(LookupResponse.From(list, refresh.Items));
    }

    // ---- responses ----

    private static async Task<LibraryPreview> PreviewOfAsync(ZelvoDbContext db, LibraryInstaller installer, LibraryPackage package, CancellationToken cancellationToken)
    {
        var content = LibraryContent.Read(package.Content) ?? new LibraryContent();
        var declaration = LibraryInstaller.ReadDeclaration(package.Declaration) ?? new ConnectorDeclaration();
        var install = await db.LibraryInstalls.AsNoTracking().SingleOrDefaultAsync(i => i.Key == package.Key, cancellationToken);
        var installed = install is null || install.PackageId == package.Id ? null : await db.LibraryPackages.AsNoTracking().SingleOrDefaultAsync(p => p.Id == install.PackageId, cancellationToken);
        var manifest = new ConnectorPackageManifest { Key = package.Key, Version = package.Version, Name = new ConnectorText(package.Name.En, package.Name.Ar), Declaration = declaration };
        return new LibraryPreview(
            PackageSummary.From(package), declaration, installed?.Version, installed is null ? null : LibraryInstaller.More(LibraryInstaller.ReadDeclaration(installed.Declaration), declaration),
            await installer.ItemsAsync(package.Key, content, cancellationToken),
            [.. content.Connectors.Select(c => new LibraryConnectorPreview(c.Key, c.Name, c.Rest?.BaseUrl, c.Rest?.Auth.ToString(),
                [.. (c.Rest?.Operations ?? []).Select(o => new LibraryOperationPreview(o.Key, new ConnectorText(o.Name.En, o.Name.Ar), o.Method, o.Path))]))],
            [.. content.Scripts.Select(s => new LibraryScriptPreview(s.Key, s.Name, s.Role, s.Scopes ?? [], s.Hosts ?? [], s.Secrets ?? [], s.Schedule?.Kind.ToString()))],
            [.. content.Runbooks.Select(r => (Runbook: r, Uses: declaration.Runbooks.FirstOrDefault(u => u.Key == r.Key)))
                .Select(r => new LibraryRunbookPreview(r.Runbook.Key, r.Runbook.Name, r.Runbook.Description, r.Runbook.ProposedRisk, r.Runbook.ChangesSystems,
                    [.. (LibraryRunbooks.Steps(r.Runbook, _ => Guid.Empty, _ => Guid.Empty) ?? []).Select(s => new ConnectorText(s.Name.En, s.Name.Ar))], r.Uses?.Steps ?? [], r.Uses?.Hosts ?? [], r.Uses?.Permissions ?? []))],
            package.Status == LibraryPackageStatus.Pending ? LibraryChecks.Check(manifest, content) : []);
    }

    internal static async Task<LibraryInstallResponse?> InstallResponseAsync(ZelvoDbContext db, string key, CancellationToken cancellationToken)
    {
        var install = await db.LibraryInstalls.AsNoTracking().SingleOrDefaultAsync(i => i.Key == key, cancellationToken);
        if (install is null)
        {
            return null;
        }

        var package = await db.LibraryPackages.AsNoTracking().SingleAsync(p => p.Id == install.PackageId, cancellationToken);
        var items = await db.LibraryItems.AsNoTracking().Where(i => i.PackageKey == key).OrderBy(i => i.Kind).ThenBy(i => i.ItemKey).ToListAsync(cancellationToken);
        var ids = items.Select(i => i.EntityId).ToList();
        var connectors = await db.Connectors.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var sources = await db.MonitoringSources.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var lists = await db.DataLists.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var counts = await db.DataListItems.AsNoTracking().Where(i => ids.Contains(i.DataListId) && i.Active).GroupBy(i => i.DataListId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var scripts = await db.Scripts.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var runbooks = await db.Runbooks.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
        var history = await db.LibraryPackages.AsNoTracking().Where(p => p.Key == key && p.Status != LibraryPackageStatus.Pending).OrderByDescending(p => p.ImportedAt)
            .Select(p => new LibraryVersionRef(p.Id, p.Version, p.Status, p.ImportedAt, p.DecidedAt)).ToListAsync(cancellationToken);
        return new LibraryInstallResponse(
            install.Key, PackageSummary.From(package), install.Status, LibraryInstaller.ReadDeclaration(package.Declaration) ?? new ConnectorDeclaration(),
            LibraryInstaller.ReadSettings(install.Settings), install.SecretsSet, install.ConfiguredAt,
            [.. items.Select(i => i.Kind switch
            {
                LibraryItemKind.Connector => new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, connectors.GetValueOrDefault(i.EntityId)?.Name, connectors.GetValueOrDefault(i.EntityId)?.Active ?? false, null, null, null),
                LibraryItemKind.MonitoringSource => new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, sources.GetValueOrDefault(i.EntityId)?.Name, sources.GetValueOrDefault(i.EntityId)?.Active ?? false, null, null, null),
                LibraryItemKind.Lookup => lists.GetValueOrDefault(i.EntityId) is { } l
                    ? new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, l.Name.En ?? l.Name.Ar, l.LookupConnectorId is { } lc && connectors.TryGetValue(lc, out var c) && c.Active,
                        counts.GetValueOrDefault(l.Id), l.LookupRefreshedAt, l.LookupError)
                    : new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, null, false, null, null, null),
                LibraryItemKind.Script => new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, scripts.GetValueOrDefault(i.EntityId)?.Name.En, scripts.GetValueOrDefault(i.EntityId)?.Active ?? false, null, null, null),
                LibraryItemKind.Runbook => new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, runbooks.GetValueOrDefault(i.EntityId)?.Name.En ?? runbooks.GetValueOrDefault(i.EntityId)?.Name.Ar,
                    runbooks.GetValueOrDefault(i.EntityId) is { Active: true, CurrentVersionId: not null }, null, null, null),
                _ => new LibraryItemResponse(i.Kind, i.ItemKey, i.EntityId, connectors.GetValueOrDefault(i.EntityId)?.Name, true, null, null, null),
            })],
            history, $"\"{install.Version}\"");
    }

    private static string? Cut(string? text, int max) => text is null ? null : text.Length <= max ? text : text[..max];
}

/// <summary>A package in a list.</summary>
internal sealed record PackageSummary(Guid Id, string Key, string Version, LocalizedTextDto Name, LocalizedTextDto Description, string Publisher, LibraryPackageStatus Status,
    string? FileName, string Sha256, DateTimeOffset ImportedAt)
{
    public static PackageSummary From(LibraryPackage p) =>
        new(p.Id, p.Key, p.Version, LocalizedTextDto.From(p.Name), LocalizedTextDto.From(p.Description), p.Publisher, p.Status, p.FileName, p.Sha256, p.ImportedAt);
}

/// <summary>An installed package in the list.</summary>
internal sealed record LibraryInstallSummary(string Key, string Version, LocalizedTextDto Name, string Publisher, LibraryInstallStatus Status, DateTimeOffset? ConfiguredAt, DateTimeOffset UpdatedAt);

/// <summary>A .connector file in the updates inbox.</summary>
internal sealed record LibraryInboxFile(string FileName, long Size, DateTime ModifiedAt);

/// <summary>Settings → Integrations → Library.</summary>
internal sealed record LibraryResponse(IReadOnlyList<LibraryInstallSummary> Installed, IReadOnlyList<PackageSummary> Pending, IReadOnlyList<LibraryInboxFile> Inbox, long MaxBytes);

/// <summary>An operation of a package's connector.</summary>
internal sealed record LibraryOperationPreview(string Key, ConnectorText Name, string Method, string Path);

/// <summary>A connector of a package.</summary>
internal sealed record LibraryConnectorPreview(string Key, ConnectorText? Name, string? BaseUrl, string? Auth, IReadOnlyList<LibraryOperationPreview> Operations);

/// <summary>A script of a package.</summary>
internal sealed record LibraryScriptPreview(string Key, ConnectorText? Name, string Role, IReadOnlyList<string> Scopes, IReadOnlyList<string> Hosts, IReadOnlyList<string> Secrets, string? Schedule);

/// <summary>A runbook of a package (task R3): installed as a draft.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Name">Name.</param>
/// <param name="Description">What it fixes.</param>
/// <param name="ProposedRisk">The risk level the package proposes; the approver sets it.</param>
/// <param name="ChangesSystems">Its runs are recorded as standard changes.</param>
/// <param name="StepNames">The steps' names in order.</param>
/// <param name="Steps">What the steps use, as declared.</param>
/// <param name="Hosts">The hosts they reach.</param>
/// <param name="Permissions">The Zelvo permissions its scripts act with.</param>
internal sealed record LibraryRunbookPreview(
    string Key, ConnectorText? Name, ConnectorText? Description, Zelvo.Data.Runbooks.RunbookRisk ProposedRisk, bool ChangesSystems, IReadOnlyList<ConnectorText> StepNames,
    IReadOnlyList<string> Steps, IReadOnlyList<string> Hosts, IReadOnlyList<string> Permissions);

/// <summary>A package's preview before approval.</summary>
/// <param name="Package">The package.</param>
/// <param name="Declaration">What it declares it reads and writes.</param>
/// <param name="InstalledVersion">The version installed now, for an upgrade.</param>
/// <param name="More">What it asks for that the installed version did not.</param>
/// <param name="Items">What it makes or replaces.</param>
/// <param name="Connectors">Its connectors and their operations (the workflow actions).</param>
/// <param name="Scripts">Its scripts with their access.</param>
/// <param name="Runbooks">Its runbooks, installed as drafts.</param>
/// <param name="Problems">Problems that stop the approval.</param>
internal sealed record LibraryPreview(
    PackageSummary Package, ConnectorDeclaration Declaration, string? InstalledVersion, LibraryMore? More, IReadOnlyList<LibraryPreviewItem> Items,
    IReadOnlyList<LibraryConnectorPreview> Connectors, IReadOnlyList<LibraryScriptPreview> Scripts, IReadOnlyList<LibraryRunbookPreview> Runbooks, IReadOnlyList<LibraryProblem> Problems);

/// <summary>What an installed package made.</summary>
internal sealed record LibraryItemResponse(LibraryItemKind Kind, string Key, Guid EntityId, string? Name, bool On, int? Items, DateTimeOffset? RefreshedAt, string? Error);

/// <summary>A version of an installed package.</summary>
internal sealed record LibraryVersionRef(Guid Id, string Version, LibraryPackageStatus Status, DateTimeOffset ImportedAt, DateTimeOffset? DecidedAt);

/// <summary>An installed package.</summary>
internal sealed record LibraryInstallResponse(
    string Key, PackageSummary Package, LibraryInstallStatus Status, ConnectorDeclaration Declaration, IReadOnlyDictionary<string, string> Settings, IReadOnlyList<string> SecretsSet,
    DateTimeOffset? ConfiguredAt, IReadOnlyList<LibraryItemResponse> Items, IReadOnlyList<LibraryVersionRef> Versions, string Etag);

/// <summary>A configured package with the new monitoring sources' webhook tokens (shown once).</summary>
internal sealed record LibraryConfigured(LibraryInstallResponse Install, IReadOnlyDictionary<string, string> Tokens);

/// <summary>A lookup's state.</summary>
internal sealed record LookupResponse(Guid Id, string Key, Guid? ConnectorId, string? Operation, int? CacheMinutes, int Items, DateTimeOffset? RefreshedAt, string? Error)
{
    public static LookupResponse From(DataList l, int items) => new(l.Id, l.Key, l.LookupConnectorId, l.LookupOperation, l.LookupCacheMinutes, items, l.LookupRefreshedAt, l.LookupError);
}

/// <summary>Approving a package.</summary>
public sealed class ApproveLibraryPackageRequest
{
    /// <summary><c>keep</c> or <c>replace</c> for each item that exists (by its choice key, for example <c>connector:jira</c>).</summary>
    public Dictionary<string, string>? Choices { get; init; }
}

/// <summary>Configuring a package.</summary>
public sealed class ConfigureLibraryRequest
{
    /// <summary>The settings by key.</summary>
    public Dictionary<string, string>? Settings { get; init; }

    /// <summary>Secrets by key (only those to set or change).</summary>
    public Dictionary<string, string>? Secrets { get; init; }
}

/// <summary>Making a data list a lookup.</summary>
public sealed class SetLookupRequest
{
    /// <summary>A REST connector.</summary>
    public Guid? ConnectorId { get; init; }

    /// <summary>One of its GET operations.</summary>
    [StringLength(40)]
    public string? Operation { get; init; }

    /// <summary>Path of the list in the answer.</summary>
    [StringLength(200)]
    public string? ItemsPath { get; init; }

    /// <summary>Path of each item's value.</summary>
    [StringLength(200)]
    public string? ValuePath { get; init; }

    /// <summary>Path of each item's English label.</summary>
    [StringLength(200)]
    public string? LabelPath { get; init; }

    /// <summary>Path of each item's Arabic label.</summary>
    [StringLength(200)]
    public string? LabelArPath { get; init; }

    /// <summary>Minutes to keep the items (5–1,440).</summary>
    public int CacheMinutes { get; init; } = 15;

    /// <summary>Make it a list kept by hand again.</summary>
    public bool Clear { get; init; }
}
