using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zelvo.Api.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>
/// Task M3 (decision 23): the realm's password policy (common-password blocklist, the
/// organisation's own words, the optional breached-password check) and the internal range
/// address Keycloak asks for the breached-password check.
/// </summary>
public sealed class PasswordPolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A token made at run time (never a literal in tests).
    private static readonly string Token = Guid.NewGuid().ToString("N");

    [Fact]
    public void The_policy_has_the_blocklist_and_context_words_and_the_breached_check_only_when_on()
    {
        var off = KeycloakRealmProvisioner.PasswordPolicy(new IdentityOptions());
        Assert.Contains("length(12)", off, StringComparison.Ordinal);
        Assert.Contains("passwordBlacklist(zelvo-common-passwords.txt)", off, StringComparison.Ordinal);
        Assert.Contains("zelvoContextWords", off, StringComparison.Ordinal);
        Assert.DoesNotContain("zelvoBreachedPassword", off, StringComparison.Ordinal);

        var on = new IdentityOptions();
        on.BreachedPasswords.Enabled = true;
        Assert.EndsWith(" and zelvoBreachedPassword", KeycloakRealmProvisioner.PasswordPolicy(on), StringComparison.Ordinal);
        Assert.Equal(5, new IdentityOptions().MaxSessionsPerPerson);
    }

    [Fact]
    public void The_tenants_words_are_its_slug_and_names()
    {
        var tenant = new Tenant { Slug = "demo-municipality", Name = new LocalizedText("Demo Municipality", "بلدية العرض") };
        Assert.Equal("demo-municipality\nDemo Municipality\nبلدية العرض", KeycloakRealmProvisioner.ContextWords(tenant));
    }

    [Fact]
    public void The_blocklist_holds_100000_lower_case_passwords_the_length_rule_lets_through()
    {
        var file = Path.Combine(RepositoryRoot(), "src", "keycloak", "password-blacklists", KeycloakRealmProvisioner.BlocklistFile);
        var lines = File.ReadAllLines(file);
        Assert.Equal(100_000, lines.Length);
        Assert.Equal(lines.Length, lines.Distinct(StringComparer.Ordinal).Count());
        Assert.All(lines, l => Assert.True(l.Length is >= 12 and <= 128 && !l.Any(char.IsUpper), "an entry is not 12-128 lower-case characters"));
    }

    [Fact]
    public async Task The_range_address_needs_the_token_and_the_check_turned_on()
    {
        using var range = new FakeRangeHandler();
        await using var factory = new ApiFactory()
            .WithSetting("Identity:BreachedPasswords:Enabled", "true")
            .WithSetting("Identity:BreachedPasswords:Token", Token)
            .WithServices(s =>
            {
                s.RemoveAll<PwnedRangeClient>();
                s.AddSingleton(sp => new PwnedRangeClient(sp.GetRequiredService<IOptions<IdentityOptions>>(), NullLogger<PwnedRangeClient>.Instance, range));
            });
        using var client = factory.CreateClient();

        async Task<HttpResponseMessage> AskAsync(string prefix, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/passwords/pwned-range/{prefix}");
            if (token is not null)
            {
                request.Headers.Add(BreachedPasswordEndpoints.TokenHeader, token);
            }

            return await client.SendAsync(request, Ct);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync("ABCDE", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync("ABCDE", Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync("ABCDEF", Token)).StatusCode);
        Assert.Empty(range.Requests);

        var answer = await AskAsync("abcde", Token);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(FakeRangeHandler.Body, await answer.Content.ReadAsStringAsync(Ct));
        var sent = Assert.Single(range.Requests);
        Assert.Equal("https://api.pwnedpasswords.com/range/ABCDE", sent.Uri);
        Assert.True(sent.Padded);

        // The range service down: Keycloak is told so and lets the password through.
        range.Fail = true;
        Assert.Equal(HttpStatusCode.BadGateway, (await AskAsync("ABCDE", Token)).StatusCode);
    }

    [Fact]
    public async Task The_range_address_is_closed_while_the_check_is_off()
    {
        await using var factory = new ApiFactory().WithSetting("Identity:BreachedPasswords:Token", Token);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/internal/passwords/pwned-range/ABCDE");
        request.Headers.Add(BreachedPasswordEndpoints.TokenHeader, Token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request, Ct)).StatusCode);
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

    private sealed class FakeRangeHandler : HttpMessageHandler
    {
        // Suffixes made at run time.
        public static readonly string Body = $"{Suffix()}:1\r\n{Suffix()}:0\r\n";

        private static string Suffix() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(18))[..35];

        public List<(string Uri, bool Padded)> Requests { get; } = [];

        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.TryGetValues("Add-Padding", out var padding) && padding.Contains("true")));
            return Task.FromResult(Fail
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
        }
    }
}
