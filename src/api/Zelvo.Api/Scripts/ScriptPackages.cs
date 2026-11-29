using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Apps;
using Zelvo.Data;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Scripts;

namespace Zelvo.Api.Scripts;

/// <summary>
/// Task X1: scripts carried by app packages (K3). An administrator's approval of the package
/// approves the script versions it carries (decision 2: "approved with the package"), so the
/// four-eyes rule of Settings → Scripts does not apply to them; the approval is audited with the
/// package and each version records its source.
/// </summary>
internal static class ScriptPackages
{
    /// <summary>
    /// Makes or updates the script of <paramref name="package"/> (checked before) with a new
    /// approved version from the package. Saves as it goes (in the approval's transaction).
    /// </summary>
    public static async Task<Script> InstallAsync(ZelvoDbContext db, PackageScript package, Guid appId, Guid? actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(package);
        var roleId = (db.Roles.Local.FirstOrDefault(r => r.Key == package.Role) ?? await db.Roles.SingleAsync(r => r.Key == package.Role, cancellationToken)).Id;
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Key == package.Key, cancellationToken);
        if (script is null)
        {
            var identity = new ApiClient
            {
                Kind = ApiClientKind.Script,
                Name = $"Script: {package.Key}".Length <= ApiClient.NameMaxLength ? $"Script: {package.Key}" : $"Script: {package.Key}"[..ApiClient.NameMaxLength],
                Description = "The identity of a script (Settings → Scripts).",
                RoleId = roleId,
                Scopes = [],
                CreatedBy = actorId,
            };
            script = new Script { Key = package.Key!, Name = package.Name!.ToValue(), ApiClientId = identity.Id, CreatedById = actorId };
            db.ApiClients.Add(identity);
            db.Scripts.Add(script);
        }

        script.Name = package.Name!.ToValue();
        script.Description = package.Description?.ToValue() ?? new LocalizedText(null, null);
        script.AppId = appId;
        script.Active = true;

        // A draft written here would block the package's version: it is kept as history.
        foreach (var draft in await db.ScriptVersions.Where(v => v.ScriptId == script.Id && v.State == ScriptVersionState.Draft).ToListAsync(cancellationToken))
        {
            draft.State = ScriptVersionState.Discarded;
        }

        var previous = await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == script.Id && v.State == ScriptVersionState.Approved, cancellationToken);
        if (previous is not null)
        {
            previous.State = ScriptVersionState.Superseded;
        }

        await db.SaveChangesAsync(cancellationToken);
        var number = (await db.ScriptVersions.Where(v => v.ScriptId == script.Id).MaxAsync(v => (int?)v.Number, cancellationToken) ?? 0) + 1;
        var version = new ScriptVersion
        {
            ScriptId = script.Id, Number = number, Source = ScriptVersionSource.AppPackage, Code = package.Code!,
            Inputs = ScriptDocuments.WriteFields(package.Inputs ?? []), Outputs = ScriptDocuments.WriteFields(package.Outputs ?? []),
            Hosts = [.. (package.Hosts ?? []).Distinct(StringComparer.Ordinal)], RoleId = roleId, Scopes = [.. (package.Scopes ?? []).Distinct(StringComparer.Ordinal)],
            TimeoutSeconds = package.TimeoutSeconds ?? 5, State = ScriptVersionState.Approved, CreatedById = actorId, UpdatedById = actorId, ApprovedById = actorId, ApprovedAt = now,
        };
        db.ScriptVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
        script.CurrentVersionId = version.Id;
        script.UpdatedAt = now;
        var client = await db.ApiClients.SingleAsync(c => c.Id == script.ApiClientId, cancellationToken);
        client.RoleId = roleId;
        client.Scopes = version.Scopes;
        client.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return script;
    }
}
