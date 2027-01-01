using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Zelvo.Api.Installation;
using Zelvo.Api.Library;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;
using Zelvo.Licensing;

namespace Zelvo.Api.Tests;

/// <summary>
/// The integration library (module 27, task X3; decisions 20 and 21) against PostgreSQL: connector
/// packages signed at run time with a throwaway vendor key from the library's own package sources,
/// checked, previewed, approved, configured, upgraded and removed; form-field lookups filled from a
/// connector operation with a fake outside system.
/// </summary>
public sealed class LibraryApiTests(DatabaseFixture database) : IDisposable
{
    private const string HostSetting = "apiHost";

    private readonly LicensingTestSupport _licensing = new();
    private readonly UpdateTestSupport _updates = new();
    private readonly FakeConnectorClients _clients = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _licensing.Dispose();
        _updates.Dispose();
    }

    /// <summary>The repository's library package sources (<c>library/&lt;key&gt;</c>).</summary>
    private static string Source(string key)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "library", key)))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "library", key);
    }

    /// <summary>Builds and signs a package from <paramref name="source"/>, optionally with a changed manifest.</summary>
    private async Task<string> PackageAsync(string source, Func<ConnectorPackageManifest, ConnectorPackageManifest>? change = null, RSA? key = null, string? keyId = null)
    {
        var manifest = System.Text.Json.JsonSerializer.Deserialize<ConnectorPackageManifest>(await File.ReadAllBytesAsync(Path.Combine(source, "manifest.json"), Ct))!;
        manifest = change?.Invoke(manifest) ?? manifest;
        var output = Path.Combine(_updates.Folder, $"{manifest.Key}-{manifest.Version}-{Guid.NewGuid():N}.connector");
        await ConnectorPackageWriter.WriteAsync(manifest, source, output, keyId ?? _licensing.KeyId, key ?? LicensingTestSupport.Key, Ct);
        return output;
    }

    private ApiFactory Factory() =>
        _licensing.Apply(ApiFactory.ForDatabase(database), developmentLicense: true).WithConnectors(_clients).WithSetting("Library:Lookups:Enabled", "false")
            .WithServices(services =>
            {
                services.AddSingleton(new InstalledVersionProvider { Current = new Version(1, 4, 0) });
                services.AddSingleton<IOptions<UpdateOptions>>(Options.Create(_updates.Options));
            });

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string package)
    {
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(File.OpenRead(package));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", Path.GetFileName(package));
        return await client.PostAsync(new Uri("/api/v1/library/imports", UriKind.Relative), form, Ct);
    }

    [Fact]
    public async Task The_first_library_packages_are_signed_read_and_need_nothing_they_do_not_declare()
    {
        foreach (var key in new[] { "jira", "servicenow", "intune-actions", "successfactors", "oracle-hcm", "sentinel", "ansible-automation", "azure-automation", "rundeck" })
        {
            var check = await ConnectorPackageReader.CheckAsync(await PackageAsync(Source(key)), _licensing.Service(), new Version(1, 4, 0), Ct);
            Assert.True(check.Passed, $"{key}: {check.Reason}");
            var (content, problems) = LibraryInstaller.Read(check);
            Assert.NotNull(content);
            Assert.True(problems.Count == 0, $"{key}: {string.Join("; ", problems.Select(p => $"{p.Path} {p.Message}"))}");
        }
    }

    [Fact]
    public async Task Changed_packages_unknown_keys_and_content_beyond_the_declaration_are_refused()
    {
        var service = _licensing.Service();
        var tampered = await PackageAsync(Source("jira"));
        using (var zip = ZipFile.Open(tampered, ZipArchiveMode.Update))
        {
            zip.GetEntry("content.json")!.Delete();
            using var stream = zip.CreateEntry("content.json").Open();
            await stream.WriteAsync("{\"connectors\":[]}"u8.ToArray(), Ct);
        }

        Assert.Equal(ConnectorPackageProblems.FileMismatch, (await ConnectorPackageReader.CheckAsync(tampered, service, new Version(1, 4, 0), Ct)).Problem);

        using var stranger = RSA.Create(3072);
        Assert.Equal(ConnectorPackageProblems.UnknownKey, (await ConnectorPackageReader.CheckAsync(await PackageAsync(Source("jira"), key: stranger, keyId: "someone-else"), service, new Version(1, 4, 0), Ct)).Problem);

        var newer = await PackageAsync(Source("jira"), m => m with { RequiresZelvo = "9.0.0" });
        Assert.Equal(ConnectorPackageProblems.ZelvoTooOld, (await ConnectorPackageReader.CheckAsync(newer, service, new Version(1, 4, 0), Ct)).Problem);

        // The same content with a declaration that leaves out its hosts and secret.
        var undeclared = await PackageAsync(Source("jira"), m => m with { Declaration = m.Declaration with { Hosts = [], Secrets = [] } });
        var check = await ConnectorPackageReader.CheckAsync(undeclared, service, new Version(1, 4, 0), Ct);
        Assert.True(check.Passed);
        var codes = LibraryInstaller.Read(check).Problems.Select(p => p.Code).ToList();
        Assert.Contains("secret-not-declared", codes);
        Assert.Contains("host-invalid", LibraryChecks.Check(check.Manifest! with { Declaration = check.Manifest!.Declaration with { Hosts = ["not a host"] } }, LibraryInstaller.Read(check).Content!).Select(p => p.Code));
        Assert.True(LibraryChecks.Declared(new ConnectorDeclaration { Hosts = ["*.atlassian.net"] }, "acme.atlassian.net"));
        Assert.False(LibraryChecks.Declared(new ConnectorDeclaration { Hosts = ["*.atlassian.net"] }, "atlassian.net.evil.example.com"));
    }

    [Fact]
    public async Task A_package_is_previewed_approved_configured_upgraded_and_removed_and_its_lookup_fills_a_form_field()
    {
        await using var factory = Factory();
        var tenant = await database.CreateTenantAsync("x3lib");
        using var admin = await factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var lead = await factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TeamLead);

        Assert.Equal(HttpStatusCode.Forbidden, (await lead.SendAsync(HttpMethod.Get, "/api/v1/library")).StatusCode);

        // Imported and previewed: the declaration, and nothing active yet.
        var uploaded = await UploadAsync(admin, await PackageAsync(Source("jira")));
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var preview = (await uploaded.JsonAsync()).AsObject();
        var packageId = Guid.Parse((string)preview["package"]!["id"]!);
        Assert.Equal(["*.atlassian.net"], preview["declaration"]!["hosts"]!.AsArray().Select(h => (string)h!));
        Assert.Equal("apiToken", (string)preview["declaration"]!["secrets"]![0]!["key"]!);
        Assert.Contains(preview["items"]!.AsArray(), i => (string)i!["choice"]! == "connector:jira" && !(bool)i["exists"]!);
        Assert.Empty(preview["problems"]!.AsArray());
        Assert.Single((await admin.SendOkAsync(HttpMethod.Get, "/api/v1/library"))["pending"]!.AsArray());

        // Approved: installed but switched off until configured.
        var installed = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/library/imports/{packageId}/approve", new { });
        Assert.Equal("NeedsConfiguration", (string)installed["status"]!);
        Assert.All(installed["items"]!.AsArray(), i => Assert.False((bool)i!["on"]!));
        Assert.Equal("package-decided", (await (await admin.SendAsync(HttpMethod.Post, $"/api/v1/library/imports/{packageId}/approve", new { })).ProblemAsync()).Code);

        // Configured: addresses only on the declared hosts; secrets kept encrypted and never returned.
        var wrongHost = await admin.SendAsync(HttpMethod.Put, "/api/v1/library/installs/jira/configuration",
            new { settings = new { siteUrl = "https://jira.example.com", email = "zelvo@example.com", projectKey = "ITSM" }, secrets = new { apiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) } });
        Assert.Equal(HttpStatusCode.BadRequest, wrongHost.StatusCode);
        Assert.Contains("settings.siteUrl", (await wrongHost.JsonAsync())["errors"]!.AsObject().Select(e => e.Key));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/v1/library/installs/jira/configuration",
            new { settings = new { siteUrl = "https://acme.atlassian.net", email = "zelvo@example.com", projectKey = "ITSM" } })).StatusCode);

        _clients.RestBody = """{"values":[{"key":"ITSM","name":"IT service management"},{"key":"HR","name":"People"}]}""";
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var configured = await admin.SendOkAsync(HttpMethod.Put, "/api/v1/library/installs/jira/configuration",
            new { settings = new { siteUrl = "https://acme.atlassian.net", email = "zelvo@example.com", projectKey = "ITSM" }, secrets = new { apiToken = token } });
        Assert.Equal("Active", (string)configured["install"]!["status"]!);
        Assert.DoesNotContain(token, configured.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(["apiToken"], configured["install"]!["secretsSet"]!.AsArray().Select(s => (string)s!));
        var lookup = configured["install"]!["items"]!.AsArray().Single(i => (string)i!["kind"]! == "Lookup")!;
        Assert.Equal(2, (int)lookup["items"]!);

        // The connector got the administrator's values, and the lookup was read through it by the API.
        await using (var db = TestData.AppContext(database, tenant))
        {
            var connector = await db.Connectors.SingleAsync(c => c.Name == "Jira", Ct);
            Assert.True(connector.Active);
            var rest = Zelvo.Connectors.ConnectorSettings.Read(connector.Settings).Rest!;
            Assert.Equal("https://acme.atlassian.net", rest.BaseUrl);
            Assert.Contains("\"key\":\"ITSM\"", rest.Operations.Single(o => o.Key == "create-issue").Body, StringComparison.Ordinal);
            Assert.NotNull(connector.CredentialCiphertext);
            Assert.Contains(_clients.RestCalls, c => c.Url.AbsoluteUri.StartsWith("https://acme.atlassian.net/rest/api/3/project/search", StringComparison.Ordinal));
            var list = await db.DataLists.SingleAsync(l => l.Key == "jira-projects", Ct);
            Assert.Equal(["HR", "ITSM"], (await db.DataListItems.Where(i => i.DataListId == list.Id && i.Active).Select(i => i.Key).ToListAsync(Ct)).Order(StringComparer.Ordinal));
            Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == "library.configured", Ct));
            var metadata = await db.AuditEvents.Where(e => e.Action.StartsWith("library.") || e.Action.StartsWith("connectors.")).Select(e => e.Metadata).ToListAsync(Ct);
            Assert.DoesNotContain(metadata, m => m != null && m.Contains(token, StringComparison.Ordinal));

            // A dropdown whose options come from the lookup offers the other system's values, checked at submission.
            var fields = await Zelvo.Tickets.Forms.DataListOptions.FillAsync(db,
                [new Zelvo.Tickets.Forms.ResolvedField(new Zelvo.Tickets.Forms.FormField { Key = "project", Label = new Zelvo.Data.Localization.LocalizedText("Project", null), Type = Zelvo.Tickets.Forms.FieldType.Dropdown, DataList = "jira-projects" }, null)], Ct);
            Assert.Equal(["ITSM", "HR"], fields.Single().Field.Options!.Select(o => o.Value));
        }

        // An item no longer offered is switched off, never deleted.
        _clients.RestBody = """{"values":[{"key":"ITSM","name":"IT service management"}]}""";
        var listId = Guid.Parse((string)lookup["entityId"]!);
        Assert.Equal(1, (int)(await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/data-lists/{listId}/lookup/refresh"))["items"]!);

        // A newer version that asks for more needs configuring again before it is switched back on.
        var upgrade = await UploadAsync(admin, await PackageAsync(Source("jira"), m => m with
        {
            Version = "1.1.0",
            Declaration = m.Declaration with { Hosts = [.. m.Declaration.Hosts, "api.atlassian.com"] },
        }));
        Assert.Equal(HttpStatusCode.Created, upgrade.StatusCode);
        var upgradePreview = (await upgrade.JsonAsync()).AsObject();
        Assert.Equal("1.0.0", (string)upgradePreview["installedVersion"]!);
        Assert.Equal(["api.atlassian.com"], upgradePreview["more"]!["hosts"]!.AsArray().Select(h => (string)h!));
        var upgradeId = Guid.Parse((string)upgradePreview["package"]!["id"]!);
        var noChoice = await admin.SendAsync(HttpMethod.Post, $"/api/v1/library/imports/{upgradeId}/approve", new { });
        Assert.Equal("choices-required", (await noChoice.ProblemAsync()).Code);
        var upgraded = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/library/imports/{upgradeId}/approve",
            new { choices = new Dictionary<string, string> { ["connector:jira"] = "replace", ["lookup:projects"] = "keep" } });
        Assert.Equal("1.1.0", (string)upgraded["package"]!["version"]!);
        Assert.Equal("NeedsConfiguration", (string)upgraded["status"]!);
        Assert.Contains(upgraded["versions"]!.AsArray(), v => (string)v!["version"]! == "1.0.0" && (string)v["status"]! == "Superseded");
        Assert.Equal("package-not-newer", (await (await UploadAsync(admin, await PackageAsync(Source("jira")))).ProblemAsync()).Code);
        var again = await admin.SendOkAsync(HttpMethod.Put, "/api/v1/library/installs/jira/configuration", new { settings = new { } });
        Assert.Equal("Active", (string)again["install"]!["status"]!);

        // Removed: switched off, kept.
        var removed = await admin.SendOkAsync(HttpMethod.Delete, "/api/v1/library/installs/jira");
        Assert.Equal("Removed", (string)removed["status"]!);
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.False((await db.Connectors.SingleAsync(c => c.Name == "Jira", Ct)).Active);
            Assert.True(await db.DataLists.AnyAsync(l => l.Key == "jira-projects", Ct));
            Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == "library.removed", Ct));
        }
    }

    [Fact]
    public async Task A_package_with_a_script_installs_it_approved_and_switched_on_with_its_settings()
    {
        await using var factory = Factory();
        var tenant = await database.CreateTenantAsync("x3script");
        using var admin = await factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var preview = (await (await UploadAsync(admin, await PackageAsync(Source("successfactors")))).JsonAsync()).AsObject();
        Assert.Equal(["proactive.trigger"], preview["scripts"]![0]!["scopes"]!.AsArray().Select(s => (string)s!));
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/library/imports/{preview["package"]!["id"]}/approve", new { });

        var bad = await admin.SendAsync(HttpMethod.Put, "/api/v1/library/installs/successfactors/configuration",
            new { settings = new Dictionary<string, string> { [HostSetting] = "api4.example.com", ["companyId"] = "ACME", ["user"] = "zelvo", ["joinerService"] = "JOINER:newJoiner" }, secrets = new { password = Guid.NewGuid().ToString("N") } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/library/installs/successfactors/configuration",
            new { settings = new Dictionary<string, string> { [HostSetting] = "api4.successfactors.com", ["companyId"] = "ACME", ["user"] = "zelvo", ["joinerService"] = "JOINER:newJoiner" }, secrets = new { password = Guid.NewGuid().ToString("N") } });

        await using var db = TestData.AppContext(database, tenant);
        var script = await db.Scripts.SingleAsync(s => s.Key == "successfactors-joiners", Ct);
        Assert.True(script.Active);
        Assert.Equal(Zelvo.Data.Scripts.ScriptScheduleKind.Daily, script.ScheduleKind);
        Assert.Contains("api4.successfactors.com", script.ScheduleInput, StringComparison.Ordinal);
        var version = await db.ScriptVersions.SingleAsync(v => v.Id == script.CurrentVersionId, Ct);
        Assert.Equal(Zelvo.Data.Scripts.ScriptVersionState.Approved, version.State);
        Assert.Equal(Zelvo.Data.Scripts.ScriptVersionSource.ConnectorPackage, version.Source);
        Assert.Equal(["api4.successfactors.com"], version.Hosts);
        Assert.Equal(["proactive.trigger"], version.Scopes);
        Assert.True(await db.ScriptSecrets.AnyAsync(s => s.ScriptId == script.Id && s.Name == "password", Ct));
    }

    [Fact]
    public async Task A_runbook_beyond_its_declaration_or_the_package_is_refused()
    {
        var check = await ConnectorPackageReader.CheckAsync(await PackageAsync(Source("ansible-automation")), _licensing.Service(), new Version(1, 4, 0), Ct);
        var content = LibraryInstaller.Read(check).Content!;
        var (manifest, runbook) = (check.Manifest!, content.Runbooks[0]);
        List<string> Codes(ConnectorDeclaration declaration, LibraryRunbook changed) =>
            [.. LibraryChecks.Check(manifest with { Declaration = declaration }, content with { Runbooks = [changed, content.Runbooks[1]] }).Select(p => p.Code)];

        var d = manifest.Declaration;
        Assert.Empty(Codes(d, runbook));
        // Undeclared, declared with a lower risk, or reaching a host it does not say.
        Assert.Contains("runbook-not-declared", Codes(d with { Runbooks = [d.Runbooks[1]] }, runbook));
        Assert.Contains("runbook-not-declared", Codes(d with { Runbooks = [d.Runbooks[0] with { Risk = "Low" }, d.Runbooks[1]] }, runbook));
        Assert.Contains("runbook-not-declared", Codes(d with { Runbooks = [d.Runbooks[0] with { Hosts = [] }, d.Runbooks[1]] }, runbook));
        Assert.Contains("runbook-missing", Codes(d with { Runbooks = [.. d.Runbooks, new ConnectorRunbookUse { Key = "another" }] }, runbook));
        // Never by itself, never the organisation's MCP tools, never a connector that is not the package's.
        Assert.Contains("automatic-not-allowed", Codes(d, runbook with { Automatic = new Runbooks.RunbookAutomatic { StartItself = true, Triggers = content.Runbooks[1].Automatic!.Triggers } }));
        Assert.Contains("step-unknown", Codes(d, runbook with { Steps = (JsonArray)JsonNode.Parse(runbook.Steps.ToJsonString().Replace("\"connector\":\"ansible\"", "\"connector\":\"other\"", StringComparison.Ordinal))! }));
        Assert.Contains("step-not-allowed", Codes(d, runbook with { Steps = [JsonNode.Parse("""{"key":"tool","type":"Mcp","name":{"en":"Tool"},"mcp":{"serverId":"6f0c0b52-3f7a-4c39-9c0e-0b6f3f1f7c11","tool":"x"}}""")] }));
        Assert.Contains("setting-kind", LibraryChecks.Check(manifest with { Declaration = d with { Settings = [d.Settings[0] with { Kind = "text" }, .. d.Settings.Skip(1)] } }, content).Select(p => p.Code));
        // Naming a host of one's own is new: an upgrade that adds it asks for more.
        Assert.Contains("address", LibraryInstaller.More(d with { Settings = [d.Settings[0] with { OwnHost = false }, .. d.Settings.Skip(1)] }, d).Settings);
    }

    [Fact]
    public async Task Runbooks_of_a_package_are_drafts_until_a_person_approves_them_and_then_follow_the_platforms_job()
    {
        await using var factory = Factory();
        var tenant = await database.CreateTenantAsync("r3runbooks");
        using var admin = await factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var other = await factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var preview = (await (await UploadAsync(admin, await PackageAsync(Source("ansible-automation")))).JsonAsync()).AsObject();
        var shown = preview["runbooks"]!.AsArray().Single(r => (string)r!["key"]! == "ansible-restart-service")!;
        Assert.Equal(["automation:ansible/launch-service-job"], shown["steps"]!.AsArray().Select(x => (string)x!));
        Assert.Equal(["{{settings.address}}"], shown["hosts"]!.AsArray().Select(x => (string)x!));
        var installed = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/library/imports/{preview["package"]!["id"]}/approve", new { });
        Assert.Equal(2, installed["items"]!.AsArray().Count(i => (string)i!["kind"]! == "Runbook" && !(bool)i["on"]!));

        // Only https addresses, but the customer's own host.
        const string path = "/api/v1/library/installs/ansible-automation/configuration";
        var secrets = new { token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, path, new { settings = new { address = "http://awx.example.com/api" }, secrets })).StatusCode);
        await admin.SendOkAsync(HttpMethod.Put, path, new { settings = new { address = "https://awx.example.com/api", restartTemplate = "7" }, secrets });

        Guid runbookId;
        await using (var db = TestData.AppContext(database, tenant))
        {
            var restart = await db.Runbooks.SingleAsync(r => r.Key == "ansible-restart-service", Ct);
            runbookId = restart.Id;
            Assert.True(restart.Active);
            Assert.Null(restart.CurrentVersionId);
            var draft = await db.RunbookVersions.SingleAsync(v => v.RunbookId == restart.Id, Ct);
            Assert.Equal((Zelvo.Data.Runbooks.RunbookVersionState.Draft, Zelvo.Data.Runbooks.RunbookVersionSource.ConnectorPackage), (draft.State, draft.Source));
            // The settings became defaults; an empty one is empty.
            Assert.Equal("7", Runbooks.RunbookDocuments.ReadInputs(draft.Inputs).Single(i => i.Key == "template").Default);
            var clear = await db.Runbooks.SingleAsync(r => r.Key == "ansible-clear-disk", Ct);
            Assert.Equal(string.Empty, Runbooks.RunbookDocuments.ReadInputs((await db.RunbookVersions.SingleAsync(v => v.RunbookId == clear.Id, Ct)).Inputs).Single(i => i.Key == "template").Default);
            Assert.NotNull(await db.AuditEvents.FirstOrDefaultAsync(e => e.Action == "runbooks.draft.saved", Ct));
        }

        // Not runnable: no approved version. It changes systems, so the draft waits for a change template of the organisation.
        var inputs = new { template = "7", host = "srv-01", service = "nginx" };
        Assert.False((await admin.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbookId}/run", new { inputs })).IsSuccessStatusCode);
        var record = await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/runbooks/{runbookId}");
        Assert.Equal(["change-template-required"], record["draft"]!["problems"]!.AsArray().Select(p => (string)p!["code"]!));

        // The administrator picks the change template; someone else approves after a dry run that calls nothing.
        var change = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/change-templates", new
        {
            name = new { en = "Restart a service", ar = "إعادة تشغيل خدمة" }, implementationPlan = "Restart it.", backoutPlan = "Start it again.",
            tasks = new[] { new { name = new { en = "Restart", ar = "إعادة التشغيل" } } },
        }, HttpStatusCode.Created)).Id();
        var content = record["draft"]!;
        var body = new
        {
            inputs = content["inputs"], steps = content["steps"], classIds = Array.Empty<Guid>(), configurationItemIds = Array.Empty<Guid>(), groupIds = Array.Empty<Guid>(),
            changesSystems = true, changeTemplateId = change, proposedRisk = "Medium",
        };
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/runbooks/{runbookId}/draft", body);
        Assert.Equal("dry-run-required", (await (await other.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbookId}/draft/approve", new { risk = "Medium" })).ProblemAsync()).Code);
        var dry = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbookId}/dry-run", new { inputs }, HttpStatusCode.Accepted);
        Assert.Equal("Succeeded", (string)(await FinishAsync(factory, admin, tenant, dry))["run"]!["status"]!);
        Assert.Empty(_clients.RestCalls);
        await other.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbookId}/draft/approve", new { risk = "Medium" });

        // The run launches the job template on the customer's own host and follows the job to its end.
        _clients.RestBody = """{"id":42,"status":"successful","content":"PLAY RECAP: ok=2 changed=1"}""";
        var started = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbookId}/run", new { inputs }, HttpStatusCode.Accepted);
        var ended = await FinishAsync(factory, admin, tenant, started);
        Assert.Equal("Succeeded", (string)ended["run"]!["status"]!);
        var calls = _clients.RestCalls.ToList();
        Assert.Equal(["https://awx.example.com/api/v2/job_templates/7/launch/", "https://awx.example.com/api/v2/jobs/42/", "https://awx.example.com/api/v2/jobs/42/stdout/?format=json&start_line=-20"],
            calls.Select(c => c.Url.AbsoluteUri));
        Assert.Equal("nginx", (string)JsonNode.Parse(calls[0].Body!)!["extra_vars"]!["service_name"]!);

        // An upgrade that changes nothing of it leaves the approved version; "keep" leaves the other alone.
        var upgrade = (await (await UploadAsync(admin, await PackageAsync(Source("ansible-automation"), m => m with { Version = "1.0.1" }))).JsonAsync()).AsObject();
        Assert.False((bool)upgrade["more"]!["any"]!);
        var choices = upgrade["items"]!.AsArray().ToDictionary(i => (string)i!["choice"]!, i => (string)i!["choice"]! == "runbook:ansible-clear-disk" ? "keep" : "replace");
        Assert.Equal("Active", (string)(await other.SendOkAsync(HttpMethod.Post, $"/api/v1/library/imports/{upgrade["package"]!["id"]}/approve", new { choices }))["status"]!);
        await using (var db = TestData.AppContext(database, tenant))
        {
            var versions = await db.RunbookVersions.Where(v => v.RunbookId == runbookId).OrderBy(v => v.Number).ToListAsync(Ct);
            Assert.Equal([Zelvo.Data.Runbooks.RunbookVersionState.Approved, Zelvo.Data.Runbooks.RunbookVersionState.Discarded], versions.Select(v => v.State));
            Assert.Equal(change, versions[1].ChangeTemplateId);
            Assert.Single(await db.RunbookVersions.Where(v => v.RunbookId != runbookId).ToListAsync(Ct));
        }

        // Removed: switched off, kept.
        await admin.SendOkAsync(HttpMethod.Delete, "/api/v1/library/installs/ansible-automation");
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.All(await db.Runbooks.ToListAsync(Ct), r => Assert.False(r.Active));
        }
    }

    // Goes on until the run ends; the pauses between looks at the job are cut short.
    private async Task<JsonObject> FinishAsync(ApiFactory factory, HttpClient client, Tenant tenant, JsonObject started)
    {
        var id = Guid.Parse((string)started["run"]!["id"]!);
        var jobs = factory.Services.GetRequiredService<Runbooks.RunbookJobs>();
        for (var turn = 0; turn < 20; turn++)
        {
            await jobs.RunOnceAsync(tenant.Id, Ct);
            var now = await client.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{id}");
            if (now["run"]!["finishedAt"] is not null)
            {
                return now;
            }

            await using var db = TestData.AppContext(database, tenant);
            await db.RunbookRuns.Where(r => r.Id == id).ExecuteUpdateAsync(x => x.SetProperty(r => r.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
        }

        throw new InvalidOperationException("The run did not end.");
    }
}
