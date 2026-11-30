namespace Zelvo.Api.Library;

/// <summary>Registers the integration library (module 27, task X3) in the API.</summary>
internal static class LibrarySetup
{
    public static IServiceCollection AddZelvoLibrary(this IServiceCollection services)
    {
        services.AddScoped<FieldLookups>();
        services.AddScoped<LibraryInstaller>();
        services.AddSingleton<LookupJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<LookupJobs>());
        return services;
    }

    public static RouteGroupBuilder MapZelvoLibraryEndpoints(this RouteGroupBuilder group) => group.MapLibraryEndpoints();
}
