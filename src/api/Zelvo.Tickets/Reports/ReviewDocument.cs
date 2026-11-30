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

/// <summary>A labelled value of a review PDF (an impact figure).</summary>
public sealed record ReviewFact(string Label, string Value);

/// <summary>A section of a review PDF with the timeline references it rests on.</summary>
public sealed record ReviewSection(string Heading, string Text, string Sources);

/// <summary>A timeline row of a review PDF.</summary>
public sealed record ReviewTimelineRow(string Ref, string At, string What, string Source);

/// <summary>An action item row of a review PDF.</summary>
public sealed record ReviewActionRow(string Title, string Kind, string Owner, string Due, string State);

/// <summary>
/// What a post-incident review export prints (its parameters, task P1): every text already in the
/// export's language with the asker's calendar and digits, so the worker needs nothing else.
/// </summary>
public sealed record ReviewSheet(
    string Number, string Title, string Incident, string Status, string AsAt, IReadOnlyList<ReviewFact> Facts, IReadOnlyList<ReviewSection> Sections,
    IReadOnlyList<ReviewTimelineRow> Timeline, IReadOnlyList<ReviewActionRow> Actions)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>The sheet in <paramref name="json"/>, or <see langword="null"/>.</summary>
    public static ReviewSheet? Read(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<ReviewSheet>(json, Json);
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
/// A post-incident review as a branded A4 PDF (module 24, task P1): the facts, each section with
/// the timeline entries it rests on, the timeline with each entry's source and the action items;
/// right to left in Arabic, "Powered by Zelvo" in the footer.
/// </summary>
public static class ReviewDocument
{
    /// <summary>The HTML document.</summary>
    public static string Html(BrandingValue branding, LocalizedText organisation, BrandingImage? logo, ReviewSheet sheet, string language, string? fontsDirectory)
    {
        ArgumentNullException.ThrowIfNull(branding);
        ArgumentNullException.ThrowIfNull(organisation);
        ArgumentNullException.ThrowIfNull(sheet);
        var rtl = language == LocalizedText.Arabic;
        var colour = BrandingValue.IsColour(branding.LightColour) ? branding.LightColour : BrandingValue.DefaultLightColour;
        string T(string key) => ReportTexts.Get(language, key);
        var html = new StringBuilder(32768);
        html.Append(CultureInfo.InvariantCulture, $$"""
            <!DOCTYPE html>
            <html lang="{{language}}" dir="{{(rtl ? "rtl" : "ltr")}}">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; font-src file: data:">
            <title>{{E(sheet.Number)}}</title>
            <style>
            {{TicketDocument.FontFaces(branding.FontFamily, fontsDirectory)}}
            @page { size: A4; margin: 16mm 14mm 18mm; }
            body { font-family: "{{branding.FontFamily}}", "Noto Sans Arabic", "Noto Sans", Arial, sans-serif; color: #1a1f24; font-size: 10pt; line-height: 1.5; margin: 0; }
            header { display: flex; align-items: center; gap: 12pt; border-block-end: 3pt solid {{colour}}; padding-block-end: 8pt; margin-block-end: 10pt; }
            header img { max-height: 32pt; max-width: 140pt; }
            .product { font-size: 14pt; font-weight: 700; color: {{colour}}; }
            .organisation { color: #4a5560; }
            h1 { font-size: 16pt; margin: 0 0 2pt; }
            h2 { font-size: 12pt; margin: 14pt 0 4pt; color: {{colour}}; }
            .meta { color: #4a5560; margin: 0 0 8pt; }
            dl { display: grid; grid-template-columns: max-content 1fr; gap: 2pt 12pt; margin: 0; }
            dt { color: #4a5560; }
            dd { margin: 0; }
            p.text { white-space: pre-wrap; margin: 0 0 2pt; }
            .sources { color: #4a5560; font-size: 8pt; }
            table { border-collapse: collapse; width: 100%; }
            th { text-align: start; padding: 3pt 5pt; background: #f1f4f7; font-weight: 600; }
            td { padding: 3pt 5pt; border-block-end: 0.5pt solid #d5dce3; vertical-align: top; }
            .ref { font-family: monospace; white-space: nowrap; }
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
            <h1 dir="auto">{E(sheet.Title)}</h1>
            <p class="meta"><span dir="ltr">{E(sheet.Number)}</span> · {E(sheet.Incident)} · {E(sheet.Status)} · {E(sheet.AsAt)}</p>
            <h2>{E(T("reviewDocument.facts"))}</h2>
            <dl>
            """);
        foreach (var fact in sheet.Facts)
        {
            html.Append(CultureInfo.InvariantCulture, $"<dt>{E(fact.Label)}</dt><dd dir=\"auto\">{E(fact.Value)}</dd>\n");
        }

        html.Append("</dl>\n");
        foreach (var section in sheet.Sections)
        {
            html.Append(CultureInfo.InvariantCulture, $"<h2>{E(section.Heading)}</h2><p class=\"text\" dir=\"auto\">{E(section.Text)}</p>");
            if (section.Sources.Length > 0)
            {
                html.Append(CultureInfo.InvariantCulture, $"<p class=\"sources\">{E(T("reviewDocument.sources"))}: <span dir=\"ltr\">{E(section.Sources)}</span></p>");
            }

            html.Append('\n');
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            <h2>{E(T("reviewDocument.actions"))}</h2>
            <table><thead><tr><th>{E(T("reviewDocument.action"))}</th><th>{E(T("reviewDocument.kind"))}</th><th>{E(T("reviewDocument.owner"))}</th><th>{E(T("reviewDocument.due"))}</th><th>{E(T("reviewDocument.state"))}</th></tr></thead><tbody>

            """);
        foreach (var action in sheet.Actions)
        {
            html.Append(CultureInfo.InvariantCulture, $"<tr><td dir=\"auto\">{E(action.Title)}</td><td>{E(action.Kind)}</td><td dir=\"auto\">{E(action.Owner)}</td><td>{E(action.Due)}</td><td dir=\"auto\">{E(action.State)}</td></tr>\n");
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            </tbody></table>
            <h2>{E(T("reviewDocument.timeline"))}</h2>
            <table><thead><tr><th>{E(T("reviewDocument.ref"))}</th><th>{E(T("reviewDocument.at"))}</th><th>{E(T("reviewDocument.what"))}</th><th>{E(T("reviewDocument.source"))}</th></tr></thead><tbody>

            """);
        foreach (var row in sheet.Timeline)
        {
            html.Append(CultureInfo.InvariantCulture, $"<tr><td class=\"ref\" dir=\"ltr\">{E(row.Ref)}</td><td>{E(row.At)}</td><td dir=\"auto\">{E(row.What)}</td><td dir=\"auto\">{E(row.Source)}</td></tr>\n");
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            </tbody></table>
            <footer><span>{E(T("reviewDocument.blameless"))}</span><span>{E(T("poweredBy"))}</span></footer>
            </body>
            </html>
            """);
        return html.ToString();
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}
