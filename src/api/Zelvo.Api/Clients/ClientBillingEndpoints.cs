using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Reports;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Localization;
using Zelvo.Tickets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Clients;

/// <summary>
/// The hours a client's contract covers and the client's billing report (module 30, task T3;
/// decision 8 of the Phase 4 plan). Time and hours only: no prices, invoices or payments.
/// </summary>
internal static class ClientBillingEndpoints
{
    public static RouteGroupBuilder MapClientBillingEndpoints(this RouteGroupBuilder group)
    {
        var clients = group.MapGroup("/clients/{id:guid}").WithTags("Clients").RequireTenant();
        clients.MapGet("/contracts", ListAsync).WithName("ListClientContracts")
            .WithSummary("The hours a month the client's contract covers, one row per month it changed, newest first. Needs clients.manage or billing.read.")
            .RequireAuthorization().Produces<IReadOnlyList<ClientContractResponse>>();
        clients.MapPut("/contracts/{month}", SetAsync).WithName("SetClientContract")
            .WithSummary("Set the contract from a month (yyyy-MM) on: hoursPerMonth (0–100,000; left out ends the contract with that month) and a note on what applies beyond it, in English and Arabic. Reports of earlier months stay as they were. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces<IReadOnlyList<ClientContractResponse>>().ProducesValidationProblem();
        clients.MapDelete("/contracts/{month}", DeleteAsync).WithName("DeleteClientContract")
            .WithSummary("Take back the change of a month: the contract before it applies again. Needs clients.manage; audited.")
            .RequirePermission(Permissions.ClientsManage).Produces(StatusCodes.Status204NoContent);
        clients.MapGet("/billing", BillingAsync).WithName("GetClientBilling")
            .WithSummary("The client's billing report for a month (yyyy-MM; the last complete month by default): tickets by record type, priority and channel, time spent (billable and not, by kind of work, group and person), SLA results per priority and the contracted hours used. Never prices. For the organisation's own billing system: integrations with the scope billing.read that serve the client. Audited.")
            .RequirePermission(Permissions.BillingRead).Produces<BillingReport>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ListAsync(Guid id, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.Has(Permissions.ClientsManage) && !user.Has(Permissions.BillingRead))
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "This needs clients.manage or billing.read.");
        }

        return await db.Clients.AnyAsync(c => c.Id == id, cancellationToken) ? TypedResults.Ok(await RowsAsync(db, id, cancellationToken)) : ClientEndpoints.NotFound();
    }

    internal static async Task<IResult> SetAsync(Guid id, string month, ClientContractRequest request, ZelvoDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.Clients.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return ClientEndpoints.NotFound();
        }

        if (Month(month) is not { } from)
        {
            return MonthProblem();
        }

        if (request.HoursPerMonth is < 0 or > ClientContract.MaxHours)
        {
            return UserEndpoints.Validation("hoursPerMonth", $"Give 0 to {ClientContract.MaxHours} hours.");
        }

        var note = new LocalizedText(request.OverageNote?.En, request.OverageNote?.Ar);
        if (note.En?.Length > ClientContract.NoteMaxLength || note.Ar?.Length > ClientContract.NoteMaxLength)
        {
            return UserEndpoints.Validation("overageNote", $"Use at most {ClientContract.NoteMaxLength} characters per language.");
        }

        var contract = await db.ClientContracts.SingleOrDefaultAsync(c => c.ClientId == id && c.FromMonth == from, cancellationToken);
        if (contract is null)
        {
            contract = new ClientContract { ClientId = id, FromMonth = from };
            db.ClientContracts.Add(contract);
        }

        contract.HoursPerMonth = request.HoursPerMonth is { } hours ? Math.Round(hours, 2) : null;
        contract.OverageNote = note;
        contract.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await RowsAsync(db, id, cancellationToken));
    }

    internal static async Task<IResult> DeleteAsync(Guid id, string month, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (Month(month) is not { } from)
        {
            return MonthProblem();
        }

        var contract = await db.ClientContracts.SingleOrDefaultAsync(c => c.ClientId == id && c.FromMonth == from, cancellationToken);
        if (contract is null)
        {
            return ApiProblem.Create(StatusCodes.Status404NotFound, "contract-not-found", "The contract does not change in this month.");
        }

        db.ClientContracts.Remove(contract);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> BillingAsync(Guid id, string? month, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        DateOnly from;
        if (string.IsNullOrEmpty(month))
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), await new ReportBuilder(db).TimeZoneAsync(cancellationToken)).DateTime);
            from = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        }
        else if (Month(month) is { } given)
        {
            from = given;
        }
        else
        {
            return MonthProblem();
        }

        var scope = await ReportEndpoints.CallerScopeAsync(db, user, ReportKind.Billing, cancellationToken);
        var filter = ReportFilter.Month(from, id);
        if (scope is null || await new ReportBuilder(db).BillingAsync(filter, scope, cancellationToken) is not { } report)
        {
            return ClientEndpoints.NotFound();
        }

        await audit.RecordAsync(AuditCategory.View, "report.viewed", "report", nameof(ReportKind.Billing), ReportEndpoints.Details(filter, scope), cancellationToken);
        return TypedResults.Ok(report);
    }

    private static async Task<List<ClientContractResponse>> RowsAsync(ZelvoDbContext db, Guid id, CancellationToken cancellationToken) =>
        [.. (await db.ClientContracts.AsNoTracking().Where(c => c.ClientId == id).OrderByDescending(c => c.FromMonth).Take(240).ToListAsync(cancellationToken))
            .Select(c => new ClientContractResponse(c.FromMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture), c.HoursPerMonth, LocalizedTextDto.From(c.OverageNote), c.UpdatedAt))];

    private static DateOnly? Month(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) && month.Year is >= 2000 and <= 2100 ? month : null;

    private static ValidationProblem MonthProblem() => UserEndpoints.Validation("month", "Give the month as yyyy-MM, for example 2027-01.");
}

/// <summary>A client's contract from a month on.</summary>
public sealed class ClientContractRequest
{
    /// <summary>Billable hours a month it covers; left out ends the contract.</summary>
    public decimal? HoursPerMonth { get; init; }

    /// <summary>What applies beyond them.</summary>
    public SettingText? OverageNote { get; init; }
}

/// <summary>A client's contract from a month on.</summary>
/// <param name="Month">First month, yyyy-MM.</param>
/// <param name="HoursPerMonth">Hours covered; null when it ends.</param>
/// <param name="OverageNote">What applies beyond them.</param>
/// <param name="UpdatedAt">Last change.</param>
internal sealed record ClientContractResponse(string Month, decimal? HoursPerMonth, LocalizedTextDto OverageNote, DateTimeOffset UpdatedAt);

/// <summary>Kinds of work and contract notes that miss a language (LANG-5).</summary>
internal sealed class TimeMissingTranslations : IMissingTranslationSource
{
    public async Task<IReadOnlyList<MissingTranslation>> FindAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var missing = new List<MissingTranslation>();
        var settings = await TicketSettingKeys.ReadAsync(db, TimeSettingsValue.Key, TimeSettingsValue.Default, v => v.IsValid(), cancellationToken).ConfigureAwait(false);
        foreach (var type in settings.WorkTypes.Where(t => t.Active && !t.Name.ToText().IsComplete))
        {
            missing.Add(new MissingTranslation("time_settings", "workTypes", type.Key, type.Name.ToText().MissingLanguages));
        }

        foreach (var contract in await db.ClientContracts.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (contract.OverageNote.HasAnyValue && !contract.OverageNote.IsComplete)
            {
                missing.Add(new MissingTranslation("client_contract", contract.Id.ToString(), "overageNote", contract.OverageNote.MissingLanguages));
            }
        }

        return missing;
    }
}
