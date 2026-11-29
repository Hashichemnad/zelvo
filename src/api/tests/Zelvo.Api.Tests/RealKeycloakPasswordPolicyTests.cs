using System.Text.Json.Nodes;
using Zelvo.Api.Identity;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>
/// Task M3 against a real Keycloak with the Zelvo extension and blocklist (opt-in, like
/// <see cref="RealKeycloakPasskeyTests"/>): the realm's password policy refuses a password of the
/// common-password blocklist and one containing the organisation's words, accepts a random
/// passphrase, and the browser and UAE PASS flows end with the session limit of five.
/// </summary>
public sealed class RealKeycloakPasswordPolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Common_passwords_and_the_organisations_words_are_refused_and_sessions_are_limited()
    {
        var url = Environment.GetEnvironmentVariable("ZELVO_TEST_KEYCLOAK");
        var password = Environment.GetEnvironmentVariable("ZELVO_TEST_KEYCLOAK_ADMIN_PASSWORD");
        Assert.SkipWhen(string.IsNullOrEmpty(url) || string.IsNullOrEmpty(password), "Set ZELVO_TEST_KEYCLOAK and ZELVO_TEST_KEYCLOAK_ADMIN_PASSWORD to run against a real Keycloak.");

        using var http = new HttpClient();
        var admin = KeycloakAdminClient.ForAdministrator(http, url!, "admin", password!);
        var identity = new IdentityOptions { PublicUrl = url! };
        var provisioner = new KeycloakRealmProvisioner(admin, identity, new RealmProvisioningOptions { WebUrl = "http://localhost:3000", WebClientSecret = Guid.NewGuid().ToString("N") });
        var slug = $"pw{Guid.NewGuid():N}"[..16];
        var tenant = new Tenant { Slug = slug, Name = new LocalizedText("Lighthouse Authority", "هيئة المنارة") };
        var realm = identity.RealmFor(slug);
        await provisioner.EnsureRealmAsync(tenant, new IdentitySettings(), Ct);
        try
        {
            var representation = (await admin.GetAsync($"realms/{realm}", Ct))!;
            Assert.Equal(KeycloakRealmProvisioner.PasswordPolicy(identity), (string?)representation["passwordPolicy"]);
            Assert.Equal(KeycloakRealmProvisioner.ContextWords(tenant), (string?)representation["attributes"]![KeycloakRealmProvisioner.ContextWordsAttribute + ".tenant"]);
            Assert.NotNull(representation["attributes"]!["acr.loa.map"]);

            await admin.ApplyBrandingAsync(realm, new RealmBranding("Lighthouse Desk", "Lighthouse Desk", ["https://help.lighthouse-authority.example"]), Ct);
            representation = (await admin.GetAsync($"realms/{realm}", Ct))!;
            Assert.Equal("help.lighthouse-authority.example", (string?)representation["attributes"]![KeycloakRealmProvisioner.ContextWordsAttribute + ".hosts"]);
            // The other attributes stay (an attributes update adds, it does not replace).
            Assert.NotNull(representation["attributes"]!["acr.loa.map"]);
            Assert.NotNull(representation["attributes"]![KeycloakRealmProvisioner.ContextWordsAttribute + ".tenant"]);

            var subject = await provisioner.EnsureUserAsync(tenant, $"person-{Guid.NewGuid():N}@example.org", "Test", "Person", $"Pw-{Guid.NewGuid():N}", Ct);
            // The blocklist's first entry, read at run time (never a password literal in tests).
            var common = (await File.ReadAllLinesAsync(Path.Combine(RepositoryRoot(), "src", "keycloak", "password-blacklists", KeycloakRealmProvisioner.BlocklistFile), Ct))[0];
            var refusedCommon = await Assert.ThrowsAsync<KeycloakAdminException>(() => admin.SetPasswordAsync(realm, subject, common, Ct));
            Assert.Contains("invalidPasswordBlacklistedMessage", refusedCommon.Message, StringComparison.Ordinal);
            foreach (var word in new[] { "Lighthouse", "lighthouse-authority", "Zelvo", "المنارة" })
            {
                var refused = await Assert.ThrowsAsync<KeycloakAdminException>(() => admin.SetPasswordAsync(realm, subject, $"{word}-{Guid.NewGuid():N}"[..24], Ct));
                Assert.Contains("invalidPasswordContextWordsMessage", refused.Message, StringComparison.Ordinal);
            }

            await admin.SetPasswordAsync(realm, subject, $"Pw-{Guid.NewGuid():N}", Ct);

            foreach (var flow in new[] { "zelvo forms", UaePassProvider.AfterLoginFlow })
            {
                var steps = await admin.GetArrayAsync($"realms/{realm}/authentication/flows/{Uri.EscapeDataString(flow)}/executions", Ct);
                var limit = steps.Last(s => (int?)s!["level"] == 0)!;
                Assert.Equal((KeycloakRealmProvisioner.SessionLimitStep, "REQUIRED"), ((string?)limit["providerId"], (string?)limit["requirement"]));
                var config = (await admin.GetAsync($"realms/{realm}/authentication/config/{(string)limit["authenticationConfig"]!}", Ct))!["config"]!;
                Assert.Equal(("5", "Terminate oldest session"), ((string?)config["userRealmLimit"], (string?)config["behavior"]));
            }

            // Running again adds nothing and keeps the hosts.
            await provisioner.EnsureRealmAsync(tenant, new IdentitySettings(), Ct);
            Assert.NotNull((await admin.GetAsync($"realms/{realm}", Ct))!["attributes"]![KeycloakRealmProvisioner.ContextWordsAttribute + ".hosts"]);
            var again = await admin.GetArrayAsync($"realms/{realm}/authentication/flows/{Uri.EscapeDataString("zelvo forms")}/executions", Ct);
            Assert.Single(again, s => (string?)s!["providerId"] == KeycloakRealmProvisioner.SessionLimitStep);
        }
        finally
        {
            using (await admin.SendAsync(HttpMethod.Delete, $"realms/{realm}", null, Ct))
            {
            }
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Zelvo.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
