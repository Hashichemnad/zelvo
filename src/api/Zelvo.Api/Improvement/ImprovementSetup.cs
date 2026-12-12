using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Localization;

namespace Zelvo.Api.Improvement;

/// <summary>Registers continual improvement (module 25, tasks P2 and P3) in the API.</summary>
internal static class ImprovementSetup
{
    public static IServiceCollection AddZelvoImprovement(this IServiceCollection services)
    {
        services.AddSingleton<IMissingTranslationSource, ImprovementMissingTranslations>();
        services.AddScoped<VoiceThemeDetector>();
        services.AddSingleton<VoiceThemeJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<VoiceThemeJobs>());

        // Task P3: experience surveys, sent in the background.
        services.AddScoped<SurveySender>();
        services.AddScoped<ImprovementDueAlerts>();
        services.AddSingleton<ImprovementJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<ImprovementJobs>());
        services.AddSingleton<SurveyJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<SurveyJobs>());
        return services;
    }

    public static RouteGroupBuilder MapZelvoImprovementEndpoints(this RouteGroupBuilder group)
    {
        group.MapVoiceThemeEndpoints().MapImprovementEndpoints().MapSurveyEndpoints().MapExperienceTargetEndpoints();
        var settings = group.MapGroup("/settings/improvement").WithTags("Settings").RequireTenant();
        settings.MapGet("/", async (TenantSettingsStore store, CancellationToken ct) => TypedResults.Ok(await store.GetAsync(ImprovementSettings.Register, ct)))
            .WithName("GetImprovementSettings").WithSummary("The improvement register's number prefix (CSI by default). Needs improvement.manage.")
            .RequirePermission(Permissions.ImprovementManage).Produces<ImprovementSettingsValue>();
        settings.MapPut("/", UpdateAsync).WithName("UpdateImprovementSettings")
            .WithSummary("Change the register's number prefix (2–10 capital letters); numbers already given stay. Needs improvement.manage; audited.")
            .RequirePermission(Permissions.ImprovementManage).Produces<ImprovementSettingsValue>().ProducesValidationProblem();
        return group;
    }

    private static async Task<Results<Ok<ImprovementSettingsValue>, ValidationProblem>> UpdateAsync(
        UpdateImprovementSettingsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var value = new ImprovementSettingsValue(request.NumberPrefix?.Trim() ?? (await store.GetAsync(ImprovementSettings.Register, cancellationToken)).NumberPrefix);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("numberPrefix", "Use 2–10 capital letters A–Z for the prefix.");
        }

        await store.SetAsync(ImprovementSettings.Register, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(value);
    }
}

/// <summary>Changes to the improvement register settings.</summary>
public sealed class UpdateImprovementSettingsRequest
{
    /// <summary>Prefix of item numbers.</summary>
    public string? NumberPrefix { get; init; }
}

/// <summary>Improvement items and open themes that miss a language (LANG-5).</summary>
internal sealed class ImprovementMissingTranslations : IMissingTranslationSource
{
    public async Task<IReadOnlyList<MissingTranslation>> FindAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var missing = new List<MissingTranslation>();
        var items = await db.ImprovementItems.AsNoTracking().Where(i => i.Status != Data.Improvement.ImprovementStatus.Rejected)
            .Select(i => new { i.Id, i.Title }).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var item in items.Where(i => !i.Title.IsComplete))
        {
            missing.Add(new MissingTranslation("improvement_item", item.Id.ToString(), "title", item.Title.MissingLanguages));
        }

        var themes = await db.VoiceThemes.AsNoTracking().Where(t => t.Status == Data.Improvement.VoiceThemeStatus.Open)
            .Select(t => new { t.Id, t.Title }).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var theme in themes.Where(t => !t.Title.IsComplete))
        {
            missing.Add(new MissingTranslation("voice_theme", theme.Id.ToString(), "title", theme.Title.MissingLanguages));
        }

        return missing;
    }
}
