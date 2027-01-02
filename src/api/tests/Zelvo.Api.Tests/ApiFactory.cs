using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zelvo.Api.Identity;

namespace Zelvo.Api.Tests;

/// <summary>
/// Hosts the API in memory. Dependency addresses point at closed local ports unless a test
/// overrides them, so readiness reports those dependencies as unhealthy.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal)
    {
        ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Username=none;Password=none;Database=none;Timeout=1",
        ["ConnectionStrings:Redis"] = "127.0.0.1:1,abortConnect=false,connectTimeout=500",
        ["ConnectionStrings:RabbitMq"] = "amqp://guest:guest@127.0.0.1:1/",
        ["Services:OpenSearch"] = "http://127.0.0.1:1/",
        ["Services:KeycloakHealth"] = "http://127.0.0.1:1/health/ready",
        ["Identity:PublicUrl"] = TestTokens.PublicUrl,
        // Task C5: tests run the catalog jobs themselves.
        ["Catalog:Jobs:Enabled"] = "false",
        // Task E8: tests run the payment jobs themselves.
        ["Payments:Jobs:Enabled"] = "false",
        // Task F5: tests run the privacy jobs themselves.
        ["Privacy:Jobs:Enabled"] = "false",
        // Task M1: tests run the malware definitions job themselves.
        ["MalwareDefinitions:JobsEnabled"] = "false",
        // Task K4: tests run the wellbeing jobs themselves.
        ["Wellbeing:Jobs:Enabled"] = "false",
        ["Problems:Detection:Jobs:Enabled"] = "false",
        // Task P2: tests run the customer voice theme job themselves.
        ["Improvement:Themes:Jobs:Enabled"] = "false",
        // Task P3: tests send surveys themselves.
        ["Improvement:Surveys:Jobs:Enabled"] = "false",
        // Task G2: tests run the CMDB discovery jobs themselves.
        ["Cmdb:Discovery:Jobs:Enabled"] = "false",
        // Task G3: tests run the asset jobs themselves.
        ["Assets:Jobs:Enabled"] = "false",
        // Task V1: tests answer WhatsApp, SMS and Teams conversations themselves.
        ["VirtualAgent:Jobs:Enabled"] = "false",
        // Task N1: tests run the event job themselves (the background one could hold its lock or take the inbox first).
        ["Events:Jobs:Enabled"] = "false",
        // Task N3: tests run the status page job themselves (it would otherwise hold the tenant's lock at random).
        ["StatusPage:Jobs:Enabled"] = "false",
        // Task P1: tests run the review job themselves (it would otherwise start required reviews first).
        ["Reviews:Jobs:Enabled"] = "false",
        // Task M4: tests run the due-date alerts themselves (the hourly job of another class's API could send them first).
        ["Improvement:Jobs:Enabled"] = "false",
        // Task S2: tests end co-browse sessions themselves.
        ["Cobrowse:Jobs:Enabled"] = "false",
        // Task R1: tests advance runbook runs themselves.
        ["Runbooks:Jobs:Enabled"] = "false",
        // Task X3: tests read lookups themselves.
        ["Library:Lookups:Enabled"] = "false",
    };

    private readonly List<Action<IServiceCollection>> _services = [];

    public string EnvironmentName { get; init; } = "Testing";

    /// <summary>Adds or replaces services of the API under test.</summary>
    public ApiFactory WithServices(Action<IServiceCollection> configure)
    {
        _services.Add(configure);
        return this;
    }

    public ApiFactory WithSetting(string key, string value)
    {
        _settings[key] = value;
        return this;
    }

    /// <summary>What the API asked Keycloak to change.</summary>
    internal FakeKeycloakAdmin Keycloak { get; } = new();

    /// <summary>An API connected to the test database as the application role, trusting <see cref="TestTokens"/>.</summary>
    public static ApiFactory ForDatabase(DatabaseFixture database) =>
        new ApiFactory().WithSetting("ConnectionStrings:Postgres", database.AppConnectionString);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        // Real token checks, with the test signing key instead of Keycloak's.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IRealmSigningKeys>();
            services.AddSingleton<IRealmSigningKeys, TestRealmSigningKeys>();
            services.RemoveAll<IKeycloakAdmin>();
            services.AddSingleton<IKeycloakAdmin>(Keycloak);
            foreach (var configure in _services)
            {
                configure(services);
            }
        });
    }
}
