using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Localization;

namespace Zelvo.Api.Runbooks;

/// <summary>Registers runbooks (module 29) in the API.</summary>
internal static class RunbookSetup
{
    public static IServiceCollection AddZelvoRunbooks(this IServiceCollection services)
    {
        services.AddScoped<RunbookStarter>();
        services.AddScoped<RunbookEngine>();
        services.AddScoped<RunbookAutomation>();
        services.AddScoped<RunbookApprovals>();
        services.AddSingleton<RunbookSignal>();
        services.AddSingleton<RunbookJobs>();
        services.AddHostedService(sp => sp.GetRequiredService<RunbookJobs>());
        services.AddSingleton<IMissingTranslationSource, RunbookMissingTranslations>();
        return services;
    }
}

/// <summary>Tenant settings of runbooks (<c>runbooks.settings</c>).</summary>
/// <param name="SelfApproval">Authors may approve their own versions (for organisations with one administrator); off by default.</param>
/// <param name="PauseAll">Task R2: nothing starts by itself (the kill switch).</param>
/// <param name="RunsPerHour">Task R2: most automatic runs of the tenant in an hour.</param>
/// <param name="AiMayStartLowRisk">Task R2, decision 13: the AI's choice of a low-risk runbook starts by itself; off by default.</param>
internal sealed record RunbookSettingsValue(bool SelfApproval, bool PauseAll = false, int RunsPerHour = RunbookSettingsValue.DefaultRunsPerHour, bool AiMayStartLowRisk = false)
{
    public const int DefaultRunsPerHour = 100;

    public static RunbookSettingsValue Default { get; } = new(false);
}

/// <summary>The setting behind Settings → Operations → Automation.</summary>
internal static class RunbookSettings
{
    public static SettingDefinition<RunbookSettingsValue> Settings { get; } = new("runbooks.settings", RunbookSettingsValue.Default, Permissions.RunbooksApprove, v => v.RunsPerHour is >= 1 and <= 1000);
}

/// <summary>Active runbooks that miss a language (LANG-5).</summary>
internal sealed class RunbookMissingTranslations : IMissingTranslationSource
{
    public async Task<IReadOnlyList<MissingTranslation>> FindAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var missing = new List<MissingTranslation>();
        foreach (var runbook in await db.Runbooks.AsNoTracking().Where(r => r.Active).OrderBy(r => r.Number).Select(r => new { r.Id, r.Name, r.Description }).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!runbook.Name.IsComplete)
            {
                missing.Add(new MissingTranslation("runbook", runbook.Id.ToString(), "name", runbook.Name.MissingLanguages));
            }

            if (runbook.Description is { HasAnyValue: true, IsComplete: false })
            {
                missing.Add(new MissingTranslation("runbook", runbook.Id.ToString(), "description", runbook.Description.MissingLanguages));
            }
        }

        return missing;
    }
}
