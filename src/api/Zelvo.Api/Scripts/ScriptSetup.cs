using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Localization;
using Zelvo.Scripts;

namespace Zelvo.Api.Scripts;

/// <summary>Registers server-side scripts (module 28, task X1) in the API.</summary>
internal static class ScriptSetup
{
    public static IServiceCollection AddZelvoApiScripts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZelvoScripts(configuration);
        services.AddSingleton<ScriptHttpClient>();
        services.AddSingleton<IMissingTranslationSource, ScriptMissingTranslations>();
        return services;
    }
}

/// <summary>Names and descriptions of scripts that miss a language (LANG-5).</summary>
internal sealed class ScriptMissingTranslations : IMissingTranslationSource
{
    public async Task<IReadOnlyList<MissingTranslation>> FindAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var missing = new List<MissingTranslation>();
        foreach (var script in await db.Scripts.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!script.Name.IsComplete)
            {
                missing.Add(new MissingTranslation("script", script.Id.ToString(), "name", script.Name.MissingLanguages));
            }

            if (script.Description.HasAnyValue && !script.Description.IsComplete)
            {
                missing.Add(new MissingTranslation("script", script.Id.ToString(), "description", script.Description.MissingLanguages));
            }
        }

        return missing;
    }
}
