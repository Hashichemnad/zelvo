using Zelvo.Channels.Messaging;

namespace Zelvo.Api.Conversations;

/// <summary>Registers the virtual agent's conversation service (module 23, task V1) in the API.</summary>
internal static class VirtualAgentSetup
{
    public static IServiceCollection AddZelvoVirtualAgent(this IServiceCollection services)
    {
        services.AddScoped<VirtualAgentConversations>();
        services.AddScoped<ConversationFlows>();
        services.AddScoped<VirtualAgentActions>();
        services.AddScoped<IVirtualAgentInbox, VirtualAgentInbox>();
        services.AddSingleton<VirtualAgentSignal>();
        services.AddSingleton<VirtualAgentJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<VirtualAgentJobs>());
        return services;
    }
}
