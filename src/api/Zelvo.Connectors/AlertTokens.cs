using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zelvo.Data;
using Zelvo.Integrations;

namespace Zelvo.Connectors;

/// <summary>Tokens of monitoring sources.</summary>
public static class AlertIntake
{
    /// <summary>The SHA-256 (hex) of a source's token.</summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? string.Empty)));
}

/// <summary>Registers connectors for the API and the worker.</summary>
public static class ConnectorsServiceCollectionExtensions
{
    /// <summary>What both hosts need: options, clients, sync engines, the outbox and alert intake.</summary>
    public static IServiceCollection AddZelvoConnectors(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(_ => ConnectorOptions.Read(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => new ConnectorClients(sp.GetRequiredService<ConnectorOptions>(), new OutboundAddressPolicy(sp.GetRequiredService<ConnectorOptions>().Network)));
        services.TryAddSingleton<IConnectorClients>(sp => sp.GetRequiredService<ConnectorClients>());
        services.TryAddSingleton<IDiscoveryClients>(sp => sp.GetRequiredService<ConnectorClients>());
        services.TryAddScoped<DirectorySync>();
        services.TryAddScoped<CrmSync>();
        services.TryAddScoped<RestRunner>();
        services.TryAddScoped<ConnectorCallSender>();
        services.TryAddScoped<ConnectorSyncRunner>();
        if (!services.Any(d => d.ImplementationType == typeof(ConnectorOutboxInterceptor)))
        {
            services.AddZelvoSaveChangesInterceptor<ConnectorOutboxInterceptor>();
        }

        return services;
    }

    /// <summary>The worker side: syncs and calls.</summary>
    public static IServiceCollection AddZelvoConnectorJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZelvoConnectors(configuration);
        services.TryAddSingleton<ConnectorJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ConnectorJob>());
        return services;
    }
}
