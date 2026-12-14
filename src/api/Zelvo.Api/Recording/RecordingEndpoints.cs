using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Licensing;
using Zelvo.Notifications;
using Zelvo.Tickets;

namespace Zelvo.Api.Recording;

/// <summary>
/// Settings → Service desk → Recording and co-browse (module 31, tasks S1 and S2; decisions 14–18 of
/// the Phase 4 plan). Recording is on by default (only the requester starts one, after a notice, and
/// keeps it only after a preview); co-browse is on by default too (each session needs the requester's
/// consent, and control a second one).
/// </summary>
/// <param name="RecordingEnabled">Requesters may record their screen and attach it.</param>
/// <param name="MaxSeconds">Longest recording, 30 seconds to 30 minutes (default 5 minutes).</param>
/// <param name="Microphone">The person may add their voice from the microphone.</param>
/// <param name="CobrowseEnabled">Task S2: agents may ask requesters to co-browse their portal tab, and requesters may start "Get help".</param>
public sealed record RecordingSettingsValue(bool RecordingEnabled = true, int MaxSeconds = RecordingSettingsValue.DefaultSeconds, bool Microphone = true, bool CobrowseEnabled = true)
{
    /// <summary>Decision 14: five minutes.</summary>
    public const int DefaultSeconds = 300;

    /// <summary>Shortest maximum length.</summary>
    public const int MinSeconds = 30;

    /// <summary>Longest maximum length: 30 minutes.</summary>
    public const int LongestSeconds = 1800;

    /// <summary>On, five minutes, microphone allowed.</summary>
    public static RecordingSettingsValue Default { get; } = new();

    /// <summary>A valid value.</summary>
    public bool IsValid() => MaxSeconds is >= MinSeconds and <= LongestSeconds;
}

/// <summary>The setting of module 31.</summary>
internal static class RecordingSettings
{
    public static SettingDefinition<RecordingSettingsValue> Value { get; } =
        new("recording.settings", RecordingSettingsValue.Default, Permissions.SettingsManage, v => v.IsValid());

    /// <summary>The file types a recording may have: the browser records WebM, or MP4 where it records only that.</summary>
    public static IReadOnlyList<string> FileTypes { get; } = ["webm", "mp4"];

    /// <summary>A recording may run a few seconds over the maximum while the browser stops it.</summary>
    internal const int GraceSeconds = 10;

    /// <summary>
    /// Whether a file marked as a recording of <paramref name="seconds"/> may be attached: module 31 licensed,
    /// recording on, a WebM or MP4 file, and no longer than the tenant's maximum. Null when it may; a problem otherwise.
    /// Files not marked (<paramref name="seconds"/> null) are ordinary attachments.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckAsync(int? seconds, string extension, IServiceProvider services, TenantSettingsStore settings, CancellationToken cancellationToken)
    {
        if (seconds is not { } length)
        {
            return null;
        }

        if (services.GetService<ILicenseService>()?.IsModuleLicensed(LicensedModules.RecordingCobrowse) == false)
        {
            return (ProblemHttpResult)ApiProblem.Create(StatusCodes.Status403Forbidden, "module-not-licensed", "Screen recording is not part of this installation's license.");
        }

        var value = await settings.GetAsync(Value, cancellationToken).ConfigureAwait(false);
        if (!value.RecordingEnabled)
        {
            return (ProblemHttpResult)ApiProblem.Create(StatusCodes.Status409Conflict, "recording-off", "Screen recording is turned off for this organisation.");
        }

        if (!FileTypes.Contains(extension, StringComparer.Ordinal))
        {
            return (ProblemHttpResult)ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "recording-type", "A screen recording is a WebM or MP4 video.");
        }

        if (length < 1 || length > value.MaxSeconds + GraceSeconds)
        {
            return (ProblemHttpResult)ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "recording-too-long", $"Recordings can be at most {value.MaxSeconds} seconds long.");
        }

        return null;
    }
}

/// <summary>
/// Screen and voice recording (module 31, task S1; decisions 14 and 15): what the recorder in the
/// browser may do, Settings → Recording and co-browse, and the agent's request for a recording. The
/// recording itself is made in the browser, kept only after the person's preview, and attached
/// through the existing checked and scanned uploads (incident attachments and chat files with
/// <c>recordingSeconds</c>), so it follows attachment retention, copies and erasure.
/// </summary>
internal static class RecordingEndpoints
{
    public static RouteGroupBuilder MapRecordingEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/recording", GetAsync).WithTags("Recording and co-browse").WithName("GetRecordingOptions").RequireTenant()
            .WithSummary("What the screen recorder may do here: whether recording is on, its longest length in seconds, whether the microphone may be used, the largest file (the tenant's attachment limit) and which of WebM and MP4 the tenant accepts. Open to visitors (the chat window).")
            .AllowAnonymousAccess().Produces<RecordingOptionsResponse>();
        var settings = group.MapGroup("/settings/recording").WithTags("Settings").RequireTenant();
        settings.MapGet("/", async (TenantSettingsStore store, CancellationToken ct) => TypedResults.Ok(await store.GetAsync(RecordingSettings.Value, ct)))
            .WithName("GetRecordingSettings").WithSummary("Settings → Recording and co-browse: whether requesters may record their screen, the longest recording in seconds, whether the microphone is allowed and whether co-browse is on. Needs settings.manage.")
            .RequirePermission(Permissions.SettingsManage).Produces<RecordingSettingsValue>();
        settings.MapPut("/", UpdateSettingsAsync).WithName("UpdateRecordingSettings")
            .WithSummary("Change the recording and co-browse settings (only what is sent): recordingEnabled, maxSeconds of 30–1800, microphone, cobrowseEnabled. Needs settings.manage; audited.")
            .RequirePermission(Permissions.SettingsManage).Produces<RecordingSettingsValue>().ProducesValidationProblem();
        group.MapPost("/incidents/{id:guid}/recording-requests", RequestAsync).WithTags("Recording and co-browse").WithName("RequestScreenRecording").RequireTenant()
            .WithSummary("Ask the incident's requester for a screen recording (decision 15: staff ask, only the requester records): a public reply in the requester's language with the link to the recorder on their incident's page, so they are notified as for any reply. 409 recording-off while recording is turned off. Needs incidents.edit and a person; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsEdit).Produces<RecordingRequestResponse>(StatusCodes.Status201Created);
        return group;
    }

    internal static async Task<IResult> GetAsync(TenantSettingsStore settings, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(RecordingSettings.Value, cancellationToken);
        var policy = await settings.GetAsync(IncidentSettings.Attachments, cancellationToken);
        var types = RecordingSettings.FileTypes.Where(t => policy.AllowedExtensions.Contains(t, StringComparer.Ordinal)).ToList();
        return TypedResults.Ok(new RecordingOptionsResponse(value.RecordingEnabled && types.Count > 0, value.MaxSeconds, value.Microphone, policy.MaxBytes, policy.MaxSizeMb, types, value.CobrowseEnabled));
    }

    internal static async Task<Results<Ok<RecordingSettingsValue>, ValidationProblem>> UpdateSettingsAsync(
        UpdateRecordingSettingsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(RecordingSettings.Value, cancellationToken);
        var value = current with
        {
            RecordingEnabled = request.RecordingEnabled ?? current.RecordingEnabled,
            MaxSeconds = request.MaxSeconds ?? current.MaxSeconds,
            Microphone = request.Microphone ?? current.Microphone,
            CobrowseEnabled = request.CobrowseEnabled ?? current.CobrowseEnabled,
        };
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("maxSeconds", $"Choose {RecordingSettingsValue.MinSeconds} to {RecordingSettingsValue.LongestSeconds} seconds.");
        }

        await store.SetAsync(RecordingSettings.Value, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(value);
    }

    internal static async Task<IResult> RequestAsync(
        Guid id, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var ticket = await IncidentEndpoints.FindVisibleAsync(db, user, id, cancellationToken);
        if (ticket is null)
        {
            return IncidentEndpoints.NotFound();
        }

        if (ticket.State == TicketState.Closed)
        {
            return IncidentEndpoints.Closed();
        }

        if (!(await settings.GetAsync(RecordingSettings.Value, cancellationToken)).RecordingEnabled)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "recording-off", "Screen recording is turned off for this organisation.");
        }

        var me = user.Account!;
        if (ticket.RequesterId == me.Id)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "own-incident", "Record your screen from the incident's page instead.");
        }

        var requesterLanguage = await db.Users.AsNoTracking().Where(u => u.Id == ticket.RequesterId).Select(u => u.PreferredLanguage).SingleOrDefaultAsync(cancellationToken);
        var language = LocalizationSettings.IsLanguage(requesterLanguage) ? requesterLanguage!
            : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken);
        var web = Uri.TryCreate(configuration["Notifications:WebUrl"], UriKind.Absolute, out var root) && root.Scheme is "http" or "https"
            ? root : new Uri("http://localhost:3000/");
        var link = new Uri(web.AbsoluteUri.EndsWith('/') ? web : new Uri(web.AbsoluteUri + "/"), $"{language}/my-incidents/{ticket.Id}?record=1#record").AbsoluteUri;
        var body = NotificationTexts.For(language).Terms["recording.request"].Replace("{{link}}", link, StringComparison.Ordinal);
        var now = DateTimeOffset.UtcNow;
        var comment = new TicketComment
        {
            TicketId = ticket.Id,
            Visibility = CommentVisibility.Public,
            Body = body,
            Language = language,
            AuthorId = me.Id,
            ByStaff = true,
            CreatedAt = now,
        };
        db.TicketComments.Add(comment);
        audit.Add(AuditCategory.Change, "recording.requested", "ticket", ticket.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = ticket.Number, ["commentId"] = comment.Id.ToString(), ["language"] = language });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/incidents/{ticket.Id}/comments", new RecordingRequestResponse(comment.Id, language, link));
    }
}

/// <summary>What the screen recorder may do.</summary>
/// <param name="Enabled">Recording is on, and the tenant accepts WebM or MP4 files.</param>
/// <param name="MaxSeconds">Longest recording in seconds.</param>
/// <param name="Microphone">The microphone may be used.</param>
/// <param name="MaxBytes">Largest file: the tenant's attachment limit.</param>
/// <param name="MaxSizeMb">The same in megabytes.</param>
/// <param name="FileTypes">Which of webm and mp4 the tenant accepts.</param>
internal sealed record RecordingOptionsResponse(bool Enabled, int MaxSeconds, bool Microphone, long MaxBytes, int MaxSizeMb, IReadOnlyList<string> FileTypes, bool Cobrowse);

/// <summary>The public reply that asks for a recording.</summary>
/// <param name="CommentId">The reply.</param>
/// <param name="Language">The requester's language it was written in.</param>
/// <param name="Link">The link to the recorder on the requester's incident page.</param>
internal sealed record RecordingRequestResponse(Guid CommentId, string Language, string Link);

/// <summary>A change of Settings → Recording and co-browse (only what is sent).</summary>
public sealed class UpdateRecordingSettingsRequest
{
    /// <summary>Requesters may record their screen.</summary>
    public bool? RecordingEnabled { get; init; }

    /// <summary>Longest recording in seconds, 30–1800.</summary>
    [Range(RecordingSettingsValue.MinSeconds, RecordingSettingsValue.LongestSeconds)]
    public int? MaxSeconds { get; init; }

    /// <summary>The microphone may be used.</summary>
    public bool? Microphone { get; init; }

    /// <summary>Task S2: co-browse of the portal is on.</summary>
    public bool? CobrowseEnabled { get; init; }
}
