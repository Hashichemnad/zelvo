using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Connectors;
using Zelvo.Api.Runbooks;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Apps;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Integrations;
using Zelvo.Data.Library;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Licensing;
using Zelvo.Scripts;
using Zelvo.Secrets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Library;

/// <summary>An item of a package as the preview shows it: what it is, whether it is new and what choosing replace or keep means.</summary>
/// <param name="Choice">The choice key (<c>connector:jira</c>); also the key of <c>choices</c> when approving.</param>
/// <param name="Kind">Connector, MonitoringSource, Lookup, Script, Runbook or CrmMapping.</param>
/// <param name="Key">The item's key in the package.</param>
/// <param name="Name">Its name.</param>
/// <param name="Exists">Something already has it (an earlier version of the package, a script or data list with its key, a CRM connector): keep or replace.</param>
/// <param name="Existing">What exists, in words.</param>
internal sealed record LibraryPreviewItem(string Choice, LibraryItemKind Kind, string Key, ConnectorText? Name, bool Exists, string? Existing);

/// <summary>What a newer version of a package asks for that the installed one did not (decision 20: asking for more is approved again).</summary>
internal sealed record LibraryMore(
    IReadOnlyList<string> Permissions, IReadOnlyList<string> Hosts, IReadOnlyList<string> Secrets, IReadOnlyList<string> Settings, IReadOnlyList<string> Scripts,
    IReadOnlyList<string> Writes, IReadOnlyList<string> Runbooks)
{
    public bool Any => Permissions.Count + Hosts.Count + Secrets.Count + Settings.Count + Scripts.Count + Writes.Count + Runbooks.Count > 0;
}

/// <summary>
/// Installs connector packages of the integration library (module 27, task X3; product owner
/// decision 20): checks the content against its declaration, previews what it adds and what
/// exists, and on an administrator's approval makes or replaces each item (keep or replace for what
/// exists) in one transaction; nothing is active until the package is configured with its
/// settings and secrets. Removing switches everything off and keeps it.
/// </summary>
internal sealed class LibraryInstaller(ZelvoDbContext db, ISecretProtector secrets, ConnectorClients clients, IAuditLog audit, FieldLookups lookups)
{
    /// <summary>The content of a checked package, with the scripts' code read from their files.</summary>
    public static (LibraryContent? Content, List<LibraryProblem> Problems) Read(ConnectorPackageCheck check)
    {
        var content = LibraryContent.Read(check.Content);
        if (content is null || check.Manifest is null)
        {
            return (null, [new("content", "content-invalid", "The package's content.json is not in Zelvo's format.")]);
        }

        content = content with
        {
            Scripts = [.. content.Scripts.Select(s => s with { Code = check.Files.GetValueOrDefault(s.File) })],
        };
        return (content, LibraryChecks.Check(check.Manifest, content));
    }

    /// <summary>The items of <paramref name="content"/> and whether each exists already.</summary>
    public async Task<List<LibraryPreviewItem>> ItemsAsync(string packageKey, LibraryContent content, CancellationToken cancellationToken)
    {
        var tracked = await db.LibraryItems.AsNoTracking().Where(i => i.PackageKey == packageKey).ToListAsync(cancellationToken);
        bool Tracked(LibraryItemKind kind, string key) => tracked.Any(t => t.Kind == kind && t.ItemKey == key);
        var items = new List<LibraryPreviewItem>();
        foreach (var c in content.Connectors)
        {
            items.Add(new($"connector:{c.Key}", LibraryItemKind.Connector, c.Key, c.Name, Tracked(LibraryItemKind.Connector, c.Key), Tracked(LibraryItemKind.Connector, c.Key) ? "installed" : null));
        }

        foreach (var m in content.Monitoring)
        {
            items.Add(new($"monitoring:{m.Key}", LibraryItemKind.MonitoringSource, m.Key, m.Name, Tracked(LibraryItemKind.MonitoringSource, m.Key),
                Tracked(LibraryItemKind.MonitoringSource, m.Key) ? "installed" : null));
        }

        foreach (var l in content.Lookups)
        {
            var key = ListKey(packageKey, l.Key);
            var exists = Tracked(LibraryItemKind.Lookup, l.Key) ? "installed" : await db.DataLists.AnyAsync(d => d.Key == key, cancellationToken) ? "data-list" : null;
            items.Add(new($"lookup:{l.Key}", LibraryItemKind.Lookup, l.Key, l.Name, exists is not null, exists));
        }

        foreach (var s in content.Scripts)
        {
            var exists = Tracked(LibraryItemKind.Script, s.Key) ? "installed" : await db.Scripts.AnyAsync(x => x.Key == s.Key, cancellationToken) ? "script" : null;
            items.Add(new($"script:{s.Key}", LibraryItemKind.Script, s.Key, s.Name, exists is not null, exists));
        }

        foreach (var r in content.Runbooks)
        {
            var exists = Tracked(LibraryItemKind.Runbook, r.Key) ? "installed" : await db.Runbooks.AnyAsync(x => x.Key == r.Key, cancellationToken) ? "runbook" : null;
            items.Add(new($"runbook:{r.Key}", LibraryItemKind.Runbook, r.Key, r.Name, exists is not null, exists));
        }

        foreach (var m in content.CrmMappings)
        {
            var exists = await db.Connectors.AnyAsync(c => c.Kind == m.Kind, cancellationToken);
            items.Add(new($"crm:{m.Key}", LibraryItemKind.CrmMapping, m.Key, new ConnectorText(m.Kind.ToString(), m.Kind.ToString()), exists, exists ? m.Kind.ToString() : null));
        }

        return items;
    }

    /// <summary>What <paramref name="next"/> asks for that <paramref name="installed"/> did not.</summary>
    public static LibraryMore More(ConnectorDeclaration? installed, ConnectorDeclaration next)
    {
        installed ??= new ConnectorDeclaration();
        static List<string> New(IEnumerable<string> next, IEnumerable<string> before) => [.. next.Except(before, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        static IEnumerable<string> Uses(IEnumerable<ConnectorDataUse> uses) => uses.SelectMany(u => u.Fields.Select(f => $"{u.Resource}.{f}"));
        return new LibraryMore(
            New(next.Permissions, installed.Permissions), New(next.Hosts, installed.Hosts), New(next.Secrets.Select(s => s.Key), installed.Secrets.Select(s => s.Key)),
            New(next.Settings.Select(s => s.Key), installed.Settings.Select(s => s.Key))
                // A setting that may now name any host asks for more than it did.
                .Union(next.Settings.Where(s => s.OwnHost && installed.Settings.All(b => b.Key != s.Key || !b.OwnHost)).Select(s => s.Key), StringComparer.Ordinal).ToList(),
            New(next.Scripts, installed.Scripts), New(Uses(next.Writes), Uses(installed.Writes)), New(next.Runbooks.Select(r => r.Key), installed.Runbooks.Select(r => r.Key)));
    }

    public static ConnectorDeclaration? ReadDeclaration(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<ConnectorDeclaration>(json, LibraryContent.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Installs <paramref name="package"/> (inside the caller's transaction): makes new items, replaces
    /// or keeps existing ones as chosen, records them, and points the install at this version. The
    /// install needs configuring when it is new or the declaration asks for settings or secrets it
    /// did not have; otherwise replaced items take the saved configuration again.
    /// </summary>
    public async Task<JsonObject> InstallAsync(LibraryPackage package, LibraryContent content, IReadOnlyDictionary<string, string> choices, Guid actorId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var install = await db.LibraryInstalls.SingleOrDefaultAsync(i => i.Key == package.Key, cancellationToken);
        var previous = install is null ? null : await db.LibraryPackages.SingleOrDefaultAsync(p => p.Id == install.PackageId, cancellationToken);
        var declaration = ReadDeclaration(package.Declaration)!;
        var more = More(previous is null ? null : ReadDeclaration(previous.Declaration), declaration);
        var tracked = await db.LibraryItems.Where(i => i.PackageKey == package.Key).ToListAsync(cancellationToken);
        var result = new JsonObject { ["added"] = new JsonArray(), ["replaced"] = new JsonArray(), ["kept"] = new JsonArray() };
        string Choice(string key) => choices.TryGetValue(key, out var c) ? c : "add";

        void Record(string bucket, string choice) => ((JsonArray)result[bucket]!).Add(choice);

        foreach (var c in content.Connectors)
        {
            var choice = $"connector:{c.Key}";
            var item = tracked.SingleOrDefault(t => t.Kind == LibraryItemKind.Connector && t.ItemKey == c.Key);
            var existing = item is null ? null : await db.Connectors.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken);
            if (existing is not null && Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            if (existing is null)
            {
                existing = new Connector { Name = Cut(Name(c.Name, c.Key), Connector.NameMaxLength), Kind = ConnectorKind.Rest, Active = false, SyncMinutes = 60 };
                db.Connectors.Add(existing);
                if (item is null)
                {
                    db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.Connector, ItemKey = c.Key, EntityId = existing.Id });
                }
                else
                {
                    item.EntityId = existing.Id;
                }

                Record("added", choice);
            }
            else
            {
                Record("replaced", choice);
            }

            existing.Name = Cut(Name(c.Name, c.Key), Connector.NameMaxLength);
            existing.UpdatedAt = now;
        }

        foreach (var m in content.Monitoring)
        {
            var choice = $"monitoring:{m.Key}";
            var item = tracked.SingleOrDefault(t => t.Kind == LibraryItemKind.MonitoringSource && t.ItemKey == m.Key);
            var source = item is null ? null : await db.MonitoringSources.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken);
            if (source is not null && Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            if (source is null)
            {
                var name = Cut(Name(m.Name, m.Key), MonitoringSource.NameMaxLength);
                source = new MonitoringSource { Name = name, Format = m.Format, TokenHash = Zelvo.Connectors.AlertIntake.Hash(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))), Active = false };
                source.SystemUserId = (await SystemAccounts.CreateAsync(db, "monitoring", name, cancellationToken)).Id;
                db.MonitoringSources.Add(source);
                // As E7's sources: an event rule of its own that raises incidents (editable in Settings → Event rules).
                var position = await db.EventRules.Select(r => (int?)r.Position).MaxAsync(cancellationToken) ?? 0;
                db.EventRules.Add(new EventRule
                {
                    Name = new LocalizedText(Cut($"Alerts of {name}", EventRule.NameMaxLength), Cut($"تنبيهات {name}", EventRule.NameMaxLength)),
                    Position = position + 1,
                    Conditions = Events.EventConditions.Write([new Zelvo.Workflows.Rules.WorkflowCondition { Field = Events.EventConditions.Source, Op = "in", Value = new JsonArray(source.Id.ToString()) }]),
                    Action = EventRuleAction.CreateIncident,
                });
                if (item is null)
                {
                    db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.MonitoringSource, ItemKey = m.Key, EntityId = source.Id });
                }
                else
                {
                    item.EntityId = source.Id;
                }

                Record("added", choice);
            }
            else
            {
                Record("replaced", choice);
            }

            source.Format = m.Format;
            source.Mapping = (m.Format == AlertFormat.Alertmanager ? AlertMapping.Alertmanager : m.Mapping ?? new AlertMapping()).Write();
            source.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        var connectorIds = await db.LibraryItems.Where(i => i.PackageKey == package.Key && i.Kind == LibraryItemKind.Connector).ToDictionaryAsync(i => i.ItemKey, i => i.EntityId, cancellationToken);
        foreach (var l in content.Lookups)
        {
            var choice = $"lookup:{l.Key}";
            var key = ListKey(package.Key, l.Key);
            var item = tracked.SingleOrDefault(t => t.Kind == LibraryItemKind.Lookup && t.ItemKey == l.Key);
            var list = item is not null ? await db.DataLists.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken) : await db.DataLists.SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
            if (list is not null && Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            if (list is null)
            {
                list = new DataList { Key = key, Name = Text(l.Name, l.Key, DataList.NameMaxLength) };
                db.DataLists.Add(list);
                Record("added", choice);
            }
            else
            {
                Record("replaced", choice);
            }

            if (item is null)
            {
                db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.Lookup, ItemKey = l.Key, EntityId = list.Id });
            }
            else
            {
                item.EntityId = list.Id;
            }

            list.Name = Text(l.Name, l.Key, DataList.NameMaxLength);
            list.Description = Text(l.Description, string.Empty, DataList.DescriptionMaxLength);
            list.LookupConnectorId = connectorIds.GetValueOrDefault(l.Connector);
            list.LookupOperation = l.Operation;
            list.LookupItemsPath = l.ItemsPath;
            list.LookupValuePath = l.ValuePath;
            list.LookupLabelPath = l.LabelPath;
            list.LookupLabelArPath = l.LabelArPath;
            list.LookupCacheMinutes = l.CacheMinutes;
            list.LookupRefreshedAt = null;
            list.UpdatedAt = now;
        }

        foreach (var s in content.Scripts)
        {
            var choice = $"script:{s.Key}";
            var item = tracked.SingleOrDefault(t => t.Kind == LibraryItemKind.Script && t.ItemKey == s.Key);
            var script = await db.Scripts.SingleOrDefaultAsync(x => x.Key == s.Key, cancellationToken);
            if (script is not null && Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            Record(script is null ? "added" : "replaced", choice);
            script = await InstallScriptAsync(s, actorId, now, cancellationToken);
            if (item is null)
            {
                db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.Script, ItemKey = s.Key, EntityId = script.Id });
            }
            else
            {
                item.EntityId = script.Id;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        var scriptIds = await db.LibraryItems.Where(i => i.PackageKey == package.Key && i.Kind == LibraryItemKind.Script).ToDictionaryAsync(i => i.ItemKey, i => i.EntityId, cancellationToken);
        foreach (var r in content.Runbooks)
        {
            var choice = $"runbook:{r.Key}";
            var item = tracked.SingleOrDefault(t => t.Kind == LibraryItemKind.Runbook && t.ItemKey == r.Key);
            var runbook = item is not null ? await db.Runbooks.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken) : null;
            runbook ??= await db.Runbooks.SingleOrDefaultAsync(x => x.Key == r.Key, cancellationToken);
            if (runbook is not null && Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            Record(runbook is null ? "added" : "replaced", choice);
            runbook = await InstallRunbookAsync(package, r, runbook, connectorIds, scriptIds, actorId, now, cancellationToken);
            if (item is null)
            {
                db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.Runbook, ItemKey = r.Key, EntityId = runbook.Id });
            }
            else
            {
                item.EntityId = runbook.Id;
            }
        }

        foreach (var m in content.CrmMappings)
        {
            var choice = $"crm:{m.Key}";
            var crm = await db.Connectors.Where(c => c.Kind == m.Kind).ToListAsync(cancellationToken);
            if (crm.Count == 0 || Choice(choice) == "keep")
            {
                Record("kept", choice);
                continue;
            }

            foreach (var connector in crm)
            {
                var settings = ConnectorSettings.Read(connector.Settings);
                connector.Settings = (settings with { Crm = (settings.Crm ?? new CrmSettings()) with { StatusMap = m.StatusMap } }).Write();
                connector.UpdatedAt = now;
                if (!tracked.Any(t => t.Kind == LibraryItemKind.CrmMapping && t.ItemKey == m.Key))
                {
                    db.LibraryItems.Add(new LibraryItem { PackageKey = package.Key, Kind = LibraryItemKind.CrmMapping, ItemKey = m.Key, EntityId = connector.Id });
                }
            }

            Record("replaced", choice);
        }

        if (install is null)
        {
            install = new LibraryInstall { Key = package.Key, PackageId = package.Id, CreatedAt = now };
            db.LibraryInstalls.Add(install);
        }
        else if (previous is not null && previous.Id != package.Id)
        {
            previous.Status = LibraryPackageStatus.Superseded;
        }

        install.PackageId = package.Id;
        install.UpdatedAt = now;
        var missingSecrets = declaration.Secrets.Select(s => s.Key).Except(install.SecretsSet, StringComparer.Ordinal).Any();
        var savedSettings = ReadSettings(install.Settings);
        var missingSettings = declaration.Settings.Any(s => s.Required && !savedSettings.ContainsKey(s.Key));
        install.Status = install.Status == LibraryInstallStatus.Active && !more.Any && !missingSecrets && !missingSettings
            ? LibraryInstallStatus.Active
            : LibraryInstallStatus.NeedsConfiguration;
        package.Status = LibraryPackageStatus.Installed;
        await db.SaveChangesAsync(cancellationToken);

        // An unchanged configuration is applied to the replaced items again; otherwise everything waits for it.
        if (install.Status == LibraryInstallStatus.Active)
        {
            await ApplyAsync(install, package, content, savedSettings, new Dictionary<string, string>(StringComparer.Ordinal), now, cancellationToken);
        }
        else
        {
            await SwitchAsync(package.Key, on: false, now, cancellationToken);
        }

        result["needsConfiguration"] = install.Status == LibraryInstallStatus.NeedsConfiguration;
        result["asksForMore"] = more.Any;
        return result;
    }

    /// <summary>
    /// Configures an installed package with the administrator's settings and secrets: fills the
    /// settings into its connectors and scripts, checks every host against the declaration and the
    /// outgoing-request policy, keeps the secrets with <c>Zelvo.Secrets</c>, and switches it on.
    /// Returns the problems, or the new monitoring tokens (shown once).
    /// </summary>
    public async Task<(List<LibraryProblem> Problems, Dictionary<string, string> Tokens)> ConfigureAsync(
        LibraryInstall install, IReadOnlyDictionary<string, string> settings, IReadOnlyDictionary<string, string> newSecrets, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var package = await db.LibraryPackages.SingleAsync(p => p.Id == install.PackageId, cancellationToken);
        var declaration = ReadDeclaration(package.Declaration)!;
        var content = LibraryContent.Read(package.Content)!;
        var problems = new List<LibraryProblem>();
        var values = ReadSettings(install.Settings);
        foreach (var (key, value) in settings)
        {
            values[key] = value.Trim();
        }

        foreach (var key in values.Keys.Where(k => declaration.Settings.All(s => s.Key != k)).ToList())
        {
            values.Remove(key);
        }

        foreach (var s in declaration.Settings)
        {
            var value = values.GetValueOrDefault(s.Key);
            if (string.IsNullOrEmpty(value))
            {
                if (s.Required)
                {
                    problems.Add(new($"settings.{s.Key}", "setting-required", "Enter this setting."));
                }

                continue;
            }

            var bad = s.Kind switch
            {
                "url" => !Uri.TryCreate(value, UriKind.Absolute, out var u) || u.Scheme != "https" || !string.IsNullOrEmpty(u.UserInfo) || (!s.OwnHost && !LibraryChecks.Declared(declaration, u.Host)),
                "host" => !ScriptDocuments.HostName().IsMatch(value) || (!s.OwnHost && !LibraryChecks.Declared(declaration, value)),
                _ => value.Length > 500 || value.Contains('\n', StringComparison.Ordinal),
            };
            if (bad)
            {
                problems.Add(new($"settings.{s.Key}", "setting-invalid", s.OwnHost ? $"Enter {(s.Kind == "url" ? "an https:// address" : "a host name")} of your own."
                    : s.Kind is "url" or "host"
                    ? $"Enter an {(s.Kind == "url" ? "https:// address" : "host name")} on one of the package's declared hosts: {string.Join(", ", declaration.Hosts)}."
                    : "Use at most 500 characters on one line."));
            }
        }

        foreach (var (key, value) in newSecrets)
        {
            if (declaration.Secrets.All(s => s.Key != key))
            {
                problems.Add(new($"secrets.{key}", "secret-not-declared", "The package does not ask for this secret."));
            }
            else if (value.Length is 0 or > 8192)
            {
                problems.Add(new($"secrets.{key}", "secret-invalid", "Enter the secret (at most 8 KB)."));
            }
        }

        foreach (var missing in declaration.Secrets.Select(s => s.Key).Except(install.SecretsSet.Concat(newSecrets.Keys), StringComparer.Ordinal))
        {
            problems.Add(new($"secrets.{missing}", "secret-required", "Enter this secret."));
        }

        // Hosts of the customer's own, named by the settings that ask for one (task R3).
        var own = declaration.Settings.Where(s => s.OwnHost && values.ContainsKey(s.Key))
            .Select(s => s.Kind == "url" ? (Uri.TryCreate(values[s.Key], UriKind.Absolute, out var u) ? u.Host : null) : values[s.Key]).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Every address the connectors will call is one of the declared hosts and passes the outgoing-request policy.
        foreach (var c in content.Connectors.Where(c => c.Rest is not null))
        {
            var rest = LibraryChecks.Render(c.Rest!, WithEmpty(declaration, values));
            foreach (var url in new[] { rest.BaseUrl, rest.TokenUrl }.OfType<string>().Where(u => u.Length > 0))
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || !(LibraryChecks.Declared(declaration, parsed.Host) || own.Contains(parsed.Host)))
                {
                    problems.Add(new($"connectors.{c.Key}", "host-not-declared", $"{url} is not on one of the package's declared hosts."));
                }
                else if (clients.Policy.CheckUrl(url, out _) is { } code)
                {
                    problems.Add(new($"connectors.{c.Key}", "host-not-allowed", code == "url-not-https" ? "Connected systems are reached over HTTPS."
                        : $"Zelvo may not connect to {parsed.Host}. The operator can allow internal networks (Connectors:Network:AllowedPrivateNetworks)."));
                }
            }
        }

        if (problems.Count > 0)
        {
            return (problems, []);
        }

        install.Settings = JsonSerializer.Serialize(values);
        install.SecretsSet = [.. install.SecretsSet.Union(newSecrets.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        install.Status = LibraryInstallStatus.Active;
        install.ConfiguredAt = now;
        install.UpdatedAt = now;
        var tokens = await ApplyAsync(install, package, content, values, newSecrets, now, cancellationToken);
        audit.Add(AuditCategory.Admin, "library.configured", "library_install", install.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = install.Key, ["version"] = package.Version, ["settings"] = values.Keys.Order(StringComparer.Ordinal).ToList(),
            ["secrets"] = newSecrets.Keys.Order(StringComparer.Ordinal).ToList(),
        });
        await db.SaveChangesAsync(cancellationToken);

        // Lookups read their items at once.
        foreach (var list in await db.DataLists.Where(l => db.LibraryItems.Any(i => i.PackageKey == install.Key && i.Kind == LibraryItemKind.Lookup && i.EntityId == l.Id)).ToListAsync(cancellationToken))
        {
            await lookups.RefreshAsync(list, cancellationToken);
        }

        return ([], tokens);
    }

    /// <summary>Removes a package: everything it made is switched off and kept.</summary>
    public async Task RemoveAsync(LibraryInstall install, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await SwitchAsync(install.Key, on: false, now, cancellationToken);
        install.Status = LibraryInstallStatus.Removed;
        install.UpdatedAt = now;
        if (await db.LibraryPackages.SingleOrDefaultAsync(p => p.Id == install.PackageId, cancellationToken) is { } package)
        {
            package.Status = LibraryPackageStatus.Removed;
        }
    }

    private async Task<Dictionary<string, string>> ApplyAsync(LibraryInstall install, LibraryPackage package, LibraryContent content, IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string> newSecrets, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var items = await db.LibraryItems.Where(i => i.PackageKey == install.Key).ToListAsync(cancellationToken);
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal);
        values = WithEmpty(ReadDeclaration(package.Declaration)!, values);
        foreach (var c in content.Connectors)
        {
            if (items.SingleOrDefault(i => i.Kind == LibraryItemKind.Connector && i.ItemKey == c.Key) is not { } item
                || await db.Connectors.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken) is not { } connector || c.Rest is null)
            {
                continue;
            }

            connector.Settings = new ConnectorSettings { Rest = LibraryChecks.Render(c.Rest, values) }.Write();
            if (c.Credential is { } secret && newSecrets.TryGetValue(secret, out var credential))
            {
                connector.CredentialCiphertext = await secrets.ProtectAsync(ConnectorSecrets.Purpose(connector.Id), credential, cancellationToken);
                connector.CredentialSetAt = now;
                audit.Add(AuditCategory.Admin, "connectors.credential-changed", "connector", connector.Id.ToString());
            }

            connector.Active = true;
            connector.UpdatedAt = now;
        }

        foreach (var m in content.Monitoring)
        {
            if (items.SingleOrDefault(i => i.Kind == LibraryItemKind.MonitoringSource && i.ItemKey == m.Key) is not { } item
                || await db.MonitoringSources.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken) is not { } source)
            {
                continue;
            }

            if (!source.Active)
            {
                // A token for the tool's webhook, shown once.
                var token = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                source.TokenHash = Zelvo.Connectors.AlertIntake.Hash(token);
                tokens[m.Key] = token;
            }

            source.Active = true;
            source.UpdatedAt = now;
        }

        var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken);
        foreach (var s in content.Scripts)
        {
            if (items.SingleOrDefault(i => i.Kind == LibraryItemKind.Script && i.ItemKey == s.Key) is not { } item
                || await db.Scripts.SingleOrDefaultAsync(x => x.Id == item.EntityId, cancellationToken) is not { } script)
            {
                continue;
            }

            // Hosts named by a setting are the administrator's, checked against the declaration above.
            if (await db.ScriptVersions.SingleOrDefaultAsync(v => v.Id == script.CurrentVersionId, cancellationToken) is { } version)
            {
                version.Hosts = [.. (s.Hosts ?? []).Select(h => LibraryChecks.Fill(h, values)!).Where(h => ScriptDocuments.HostName().IsMatch(h)).Distinct(StringComparer.OrdinalIgnoreCase)];
            }

            foreach (var name in (s.Secrets ?? []).Where(newSecrets.ContainsKey))
            {
                var secret = await db.ScriptSecrets.SingleOrDefaultAsync(x => x.ScriptId == script.Id && x.Name == name, cancellationToken);
                if (secret is null)
                {
                    secret = new ScriptSecret { ScriptId = script.Id, Name = name, Value = string.Empty };
                    db.ScriptSecrets.Add(secret);
                }

                secret.Value = await secrets.ProtectAsync(Scripts.ScriptEndpoints.SecretPurpose(script.Id, secret.Id), newSecrets[name], cancellationToken);
            }

            if (s.Schedule is { Kind: not ScriptScheduleKind.None } schedule)
            {
                script.ScheduleKind = schedule.Kind;
                script.ScheduleEvery = schedule.Kind == ScriptScheduleKind.Minutes ? schedule.Every : null;
                script.ScheduleTime = schedule.Kind is ScriptScheduleKind.Daily or ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly ? schedule.Time : null;
                script.ScheduleDay = schedule.Kind is ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly ? schedule.Day : null;
                script.ScheduleInput = LibraryChecks.Fill((schedule.Input ?? []).ToJsonString(ScriptDocuments.Json), values,
                    v => JsonEncodedText.Encode(v, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value)!;
                script.NextRunAt = ScriptSchedule.Next(script, zone, now);
            }

            script.Active = true;
            script.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await ApplyRunbooksAsync([.. items.Where(i => i.Kind == LibraryItemKind.Runbook).Select(i => i.EntityId)], values, now, cancellationToken);
        return tokens;
    }

    /// <summary>
    /// The package's runbooks once their connectors are set up: the drafts take the settings, pin what
    /// their steps use and wait for a dry run and an approval. A draft that says what the approved
    /// version already does is dropped.
    /// </summary>
    private async Task ApplyRunbooksAsync(List<Guid> ids, IReadOnlyDictionary<string, string> values, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var runbook in await db.Runbooks.Where(r => ids.Contains(r.Id)).ToListAsync(cancellationToken))
        {
            runbook.Active = true;
            runbook.UpdatedAt = now;
            var draft = await db.RunbookVersions.SingleOrDefaultAsync(v => v.RunbookId == runbook.Id && v.State == RunbookVersionState.Draft && v.Source == RunbookVersionSource.ConnectorPackage, cancellationToken);
            if (draft is null)
            {
                continue;
            }

            var steps = RunbookDocuments.ReadSteps(draft.Steps);
            var parts = await RunbookParts.LoadAsync(db, steps, cancellationToken);
            draft.Steps = RunbookDocuments.Write(steps.Select(parts.Pin).ToList());
            draft.Inputs = RunbookDocuments.Write(RunbookDocuments.ReadInputs(draft.Inputs).Select(i => i with { Default = LibraryChecks.Fill(i.Default, values) }).ToList());
            draft.ContentHash = RunbookDocuments.Hash(draft);
            draft.UpdatedAt = now;
            if (await db.RunbookVersions.AnyAsync(v => v.Id == runbook.CurrentVersionId && v.ContentHash == draft.ContentHash, cancellationToken))
            {
                draft.State = RunbookVersionState.Discarded;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Runbook> InstallRunbookAsync(LibraryPackage package, LibraryRunbook content, Runbook? runbook, Dictionary<string, Guid> connectorIds, Dictionary<string, Guid> scriptIds,
        Guid actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var name = Text(content.Name, content.Key, Runbook.NameMaxLength);
        if (runbook is null)
        {
            var sequence = await RunbookEndpoints.NextNumberAsync(db, package.TenantId, cancellationToken);
            runbook = new Runbook { Number = RunbookEndpoints.NumberOf(sequence), Sequence = sequence, Key = content.Key, Name = name, CreatedById = actorId, Active = false };
            db.Runbooks.Add(runbook);
        }

        runbook.Name = name;
        runbook.Description = Text(content.Description, string.Empty, Runbook.DescriptionMaxLength);
        runbook.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        var versions = await db.RunbookVersions.Where(v => v.RunbookId == runbook.Id).ToListAsync(cancellationToken);
        foreach (var old in versions.Where(v => v.State == RunbookVersionState.Draft))
        {
            old.State = RunbookVersionState.Discarded;
        }

        await db.SaveChangesAsync(cancellationToken);
        var steps = LibraryRunbooks.Steps(content, k => connectorIds.TryGetValue(k, out var c) ? c : null, k => scriptIds.TryGetValue(k, out var s) ? s : null)!;
        // What the organisation chose for the version before stays: where it may act, its change template, its triggers.
        var before = versions.OrderByDescending(v => v.State == RunbookVersionState.Approved).ThenByDescending(v => v.Number).FirstOrDefault();
        var draft = new RunbookVersion
        {
            RunbookId = runbook.Id, Number = versions.Select(v => v.Number).DefaultIfEmpty(0).Max() + 1, Source = RunbookVersionSource.ConnectorPackage,
            Inputs = RunbookDocuments.Write(content.Inputs), Steps = RunbookDocuments.Write(steps), ChangesSystems = content.ChangesSystems,
            ChangeTemplateId = content.ChangesSystems ? before?.ChangeTemplateId : null, ProposedRisk = content.ProposedRisk,
            Automatic = before is not null ? before.Automatic : content.Automatic is { } automatic ? RunbookDocuments.Write(automatic) : "{}",
            ClassIds = before?.ClassIds ?? [], ItemIds = before?.ItemIds ?? [], GroupIds = before?.GroupIds ?? [], CreatedById = actorId, UpdatedById = actorId,
        };
        draft.ContentHash = RunbookDocuments.Hash(draft);
        db.RunbookVersions.Add(draft);
        audit.Add(AuditCategory.Admin, "runbooks.draft.saved", "runbook", runbook.Id.ToString(),
            new Dictionary<string, object?>(RunbookEndpoints.VersionDetails(draft)) { ["package"] = package.Key, ["packageVersion"] = package.Version });
        await db.SaveChangesAsync(cancellationToken);
        return runbook;
    }

    // Settings left empty are empty, not their placeholder.
    private static Dictionary<string, string> WithEmpty(ConnectorDeclaration declaration, IReadOnlyDictionary<string, string> values) =>
        declaration.Settings.ToDictionary(s => s.Key, s => values.GetValueOrDefault(s.Key) ?? string.Empty, StringComparer.Ordinal);

    private async Task SwitchAsync(string packageKey, bool on, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var items = await db.LibraryItems.Where(i => i.PackageKey == packageKey).ToListAsync(cancellationToken);
        var ids = items.Select(i => i.EntityId).ToList();
        foreach (var connector in await db.Connectors.Where(c => ids.Contains(c.Id) && c.Kind == ConnectorKind.Rest).ToListAsync(cancellationToken))
        {
            connector.Active = on;
            connector.UpdatedAt = now;
        }

        foreach (var source in await db.MonitoringSources.Where(s => ids.Contains(s.Id)).ToListAsync(cancellationToken))
        {
            source.Active = on;
            source.UpdatedAt = now;
        }

        foreach (var script in await db.Scripts.Where(s => ids.Contains(s.Id)).ToListAsync(cancellationToken))
        {
            script.Active = on;
            script.UpdatedAt = now;
        }

        foreach (var runbook in await db.Runbooks.Where(r => ids.Contains(r.Id)).ToListAsync(cancellationToken))
        {
            runbook.Active = on;
            runbook.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Script> InstallScriptAsync(LibraryScript package, Guid actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var roleId = (await db.Roles.SingleAsync(r => r.Key == package.Role, cancellationToken)).Id;
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Key == package.Key, cancellationToken);
        var name = Text(package.Name, package.Key, Script.NameMaxLength);
        if (script is null)
        {
            var identity = new ApiClient
            {
                Kind = ApiClientKind.Script,
                Name = Cut($"Script: {package.Key}", ApiClient.NameMaxLength),
                Description = "The identity of a script (Settings → Scripts).",
                RoleId = roleId,
                Scopes = [],
                CreatedBy = actorId,
            };
            script = new Script { Key = package.Key, Name = name, ApiClientId = identity.Id, CreatedById = actorId, Active = false };
            db.ApiClients.Add(identity);
            db.Scripts.Add(script);
        }

        script.Name = name;
        script.Description = Text(package.Description, string.Empty, Script.DescriptionMaxLength);
        script.AppId = null;
        script.Active = false;
        foreach (var draft in await db.ScriptVersions.Where(v => v.ScriptId == script.Id && v.State == ScriptVersionState.Draft).ToListAsync(cancellationToken))
        {
            draft.State = ScriptVersionState.Discarded;
        }

        if (await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == script.Id && v.State == ScriptVersionState.Approved, cancellationToken) is { } previous)
        {
            previous.State = ScriptVersionState.Superseded;
        }

        await db.SaveChangesAsync(cancellationToken);
        var number = (await db.ScriptVersions.Where(v => v.ScriptId == script.Id).MaxAsync(v => (int?)v.Number, cancellationToken) ?? 0) + 1;
        var version = new ScriptVersion
        {
            ScriptId = script.Id, Number = number, Source = ScriptVersionSource.ConnectorPackage, Code = package.Code!,
            Inputs = ScriptDocuments.WriteFields(package.Inputs ?? []), Outputs = ScriptDocuments.WriteFields(package.Outputs ?? []),
            Hosts = [.. (package.Hosts ?? []).Where(h => ScriptDocuments.HostName().IsMatch(h)).Distinct(StringComparer.OrdinalIgnoreCase)],
            RoleId = roleId, Scopes = [.. (package.Scopes ?? []).Distinct(StringComparer.Ordinal)],
            TimeoutSeconds = package.TimeoutSeconds ?? 5, State = ScriptVersionState.Approved, CreatedById = actorId, UpdatedById = actorId, ApprovedById = actorId, ApprovedAt = now,
        };
        db.ScriptVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
        script.CurrentVersionId = version.Id;
        script.UpdatedAt = now;
        var client = await db.ApiClients.SingleAsync(c => c.Id == script.ApiClientId, cancellationToken);
        client.RoleId = roleId;
        client.Scopes = version.Scopes;
        client.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return script;
    }

    public static Dictionary<string, string> ReadSettings(string? json)
    {
        try
        {
            return json is null ? new(StringComparer.Ordinal) : new Dictionary<string, string>(JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [], StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new(StringComparer.Ordinal);
        }
    }

    /// <summary>The data list key of a package's lookup.</summary>
    public static string ListKey(string packageKey, string lookupKey) => Cut($"{packageKey}-{lookupKey}", DataList.KeyMaxLength);

    private static string Name(ConnectorText? name, string fallback) => name?.En is { Length: > 0 } en ? en : name?.Ar is { Length: > 0 } ar ? ar : fallback;

    private static LocalizedText Text(ConnectorText? text, string fallback, int max) =>
        text is null || (string.IsNullOrWhiteSpace(text.En) && string.IsNullOrWhiteSpace(text.Ar))
            ? new LocalizedText(fallback.Length == 0 ? null : Cut(fallback, max), null)
            : new LocalizedText(text.En is { Length: > 0 } en ? Cut(en, max) : null, text.Ar is { Length: > 0 } ar ? Cut(ar, max) : null);

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
