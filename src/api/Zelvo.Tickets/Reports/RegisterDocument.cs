using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zelvo.Data.Branding;
using Zelvo.Data.Localization;
using Zelvo.Tickets.Branding;
using Zelvo.Tickets.Exports;

namespace Zelvo.Tickets.Reports;

/// <summary>One row of the improvement register as the PDF prints it, already in the export's language.</summary>
public sealed record RegisterRow(
    string Number, string Title, string Status, string Source, string Owner, string Target, string BenefitExpected, string BenefitAchieved, int Links);

/// <summary>
/// What an improvement register export prints (its parameters, task P2): the rows as they were when
/// the person asked, written in the export's language with their calendar and digits, so the worker
/// needs nothing else.
/// </summary>
public sealed record RegisterSheet(string AsAt, IReadOnlyList<RegisterRow> Rows)
{
    /// <summary>Most rows of one export.</summary>
    public const int MaxRows = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>The sheet in <paramref name="json"/>, or <see langword="null"/>.</summary>
    public static RegisterSheet? Read(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<RegisterSheet>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>As stored.</summary>
    public string Write() => JsonSerializer.Serialize(this, Json);
}

/// <summary>
/// The continual improvement register as a branded A4 landscape PDF (module 25, task P2), as
/// ISO/IEC 20000-1 clause 10 evidence; right to left in Arabic, "Powered by Zelvo" in the footer.
/// </summary>
public static class RegisterDocument
{
    /// <summary>The HTML document.</summary>
    public static string Html(BrandingValue branding, LocalizedText organisation, BrandingImage? logo, RegisterSheet sheet, string language, string? fontsDirectory)
    {
        ArgumentNullException.ThrowIfNull(branding);
        ArgumentNullException.ThrowIfNull(organisation);
        ArgumentNullException.ThrowIfNull(sheet);
        var rtl = language == LocalizedText.Arabic;
        var colour = BrandingValue.IsColour(branding.LightColour) ? branding.LightColour : BrandingValue.DefaultLightColour;
        string T(string key, params (string Name, string Value)[] values) => ReportTexts.Get(language, key, values);
        var title = T("registerDocument.title");
        var html = new StringBuilder(32768);
        html.Append(CultureInfo.InvariantCulture, $$"""
            <!DOCTYPE html>
            <html lang="{{language}}" dir="{{(rtl ? "rtl" : "ltr")}}">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; font-src file: data:">
            <title>{{E(title)}}</title>
            <style>
            {{TicketDocument.FontFaces(branding.FontFamily, fontsDirectory)}}
            @page { size: A4 landscape; margin: 14mm 12mm 16mm; }
            body { font-family: "{{branding.FontFamily}}", "Noto Sans Arabic", "Noto Sans", Arial, sans-serif; color: #1a1f24; font-size: 9pt; line-height: 1.45; margin: 0; }
            header { display: flex; align-items: center; gap: 12pt; border-block-end: 3pt solid {{colour}}; padding-block-end: 8pt; margin-block-end: 10pt; }
            header img { max-height: 32pt; max-width: 140pt; }
            .product { font-size: 14pt; font-weight: 700; color: {{colour}}; }
            .organisation { color: #4a5560; }
            h1 { font-size: 15pt; margin: 0 0 2pt; }
            .meta { color: #4a5560; margin: 0 0 8pt; }
            table { border-collapse: collapse; width: 100%; }
            th { text-align: start; padding: 3pt 5pt; background: #f1f4f7; font-weight: 600; vertical-align: bottom; }
            td { padding: 3pt 5pt; border-block-end: 0.5pt solid #d5dce3; vertical-align: top; }
            td.n, th.n { text-align: end; white-space: nowrap; }
            .number { font-family: monospace; white-space: nowrap; }
            tr { break-inside: avoid; }
            footer { margin-block-start: 14pt; padding-block-start: 6pt; border-block-start: 0.5pt solid #d5dce3; font-size: 8pt; color: #4a5560; display: flex; justify-content: space-between; gap: 12pt; }
            </style>
            </head>
            <body>
            <header>
            """);
        if (logo is not null)
        {
            html.Append(CultureInfo.InvariantCulture, $"""<img src="data:{logo.ContentType};base64,{Convert.ToBase64String(logo.Content)}" alt="{E(organisation.GetOrFallback(language) ?? string.Empty)}">""");
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            <div><div class="product">{E(branding.ProductNameIn(language))}</div><div class="organisation">{E(organisation.GetOrFallback(language) ?? string.Empty)}</div></div>
            </header>
            <h1>{E(title)}</h1>
            <p class="meta">{E(T("registerDocument.subtitle", ("count", sheet.Rows.Count.ToString(CultureInfo.InvariantCulture)), ("date", sheet.AsAt)))}</p>
            <table><thead><tr>
            <th>{E(T("registerDocument.number"))}</th><th>{E(T("registerDocument.item"))}</th><th>{E(T("registerDocument.status"))}</th><th>{E(T("registerDocument.source"))}</th>
            <th>{E(T("registerDocument.owner"))}</th><th>{E(T("registerDocument.target"))}</th><th>{E(T("registerDocument.benefitExpected"))}</th>
            <th>{E(T("registerDocument.benefitAchieved"))}</th><th class="n">{E(T("registerDocument.links"))}</th>
            </tr></thead><tbody>

            """);
        foreach (var row in sheet.Rows)
        {
            html.Append(CultureInfo.InvariantCulture, $"""
                <tr><td class="number" dir="ltr">{E(row.Number)}</td><td dir="auto">{E(row.Title)}</td><td>{E(row.Status)}</td><td>{E(row.Source)}</td><td dir="auto">{E(row.Owner)}</td><td>{E(row.Target)}</td><td dir="auto">{E(row.BenefitExpected)}</td><td dir="auto">{E(row.BenefitAchieved)}</td><td class="n">{E(row.Links.ToString(CultureInfo.InvariantCulture))}</td></tr>

                """);
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            </tbody></table>
            <footer><span>{E(T("registerDocument.evidence"))}</span><span>{E(T("poweredBy"))}</span></footer>
            </body>
            </html>
            """);
        return html.ToString();
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}
