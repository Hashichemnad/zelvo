using System.Globalization;
using System.Net;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Zelvo.Data.Localization;
using Zelvo.Licensing;

namespace Zelvo.Tickets.Reports;

/// <summary>The evidence report's labels and its part of the PDF pack (task Q2).</summary>
public static class EvidenceDocument
{
    /// <summary>A label of the evidence report.</summary>
    public static string Label(string language, string key, params (string Name, string Value)[] values) => ReportTexts.Get(language, "evidence." + key, values);

    /// <summary>A figure's value with its unit.</summary>
    public static string Value(EvidenceFigure figure, ReportFormat format)
    {
        ArgumentNullException.ThrowIfNull(figure);
        ArgumentNullException.ThrowIfNull(format);
        return figure.Value is not { } value ? ReportTexts.Get(format.Language, "noData") : figure.Unit switch
        {
            EvidenceUnit.Percent => format.Percent(value),
            EvidenceUnit.Minutes => ReportTexts.Get(format.Language, "minutes", ("value", format.Number(value, 1))),
            EvidenceUnit.Hours => ReportTexts.Get(format.Language, "hours", ("value", format.Number(value, 1))),
            _ => format.Number(value),
        };
    }

    /// <summary>A sample's state in words, or how many people hold a role.</summary>
    public static string State(EvidenceSample sample, ReportFormat format)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(format);
        return sample.People is { } people ? Label(format.Language, "people", ("count", format.Number(people)))
            : sample.State is { } state ? Label(format.Language, "states." + state) : string.Empty;
    }

    /// <summary>The audit log's verification in words.</summary>
    public static string Audit(EvidenceAudit? audit, ReportFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return audit is null ? Label(format.Language, "auditNever")
            : audit.Valid ? Label(format.Language, "auditValid", ("count", format.Number(audit.EventsChecked)), ("date", format.Moment(audit.VerifiedAt)))
            : Label(format.Language, "auditBroken", ("sequence", format.Number(audit.FirstInvalidSequence ?? 0)), ("date", format.Moment(audit.VerifiedAt)));
    }

    internal static void Append(StringBuilder html, EvidenceReport report, ReportFormat format)
    {
        var language = format.Language;
        string T(string key) => E(Label(language, key));
        html.Append(CultureInfo.InvariantCulture, $"""
            <p>{T("intro")}</p>
            <div class="tiles"><div class="tile"><div class="label">{T("sections.audit")}</div><div>{E(Audit(report.Audit, format))}</div>{(report.Audit?.HeadHash is { } hash
                ? $"""<div class="note">{T("headHash")}: <bdi dir="ltr" style="overflow-wrap:anywhere">{E(hash)}</bdi></div>""" : string.Empty)}</div></div>
            """);
        foreach (var section in report.Sections)
        {
            html.Append(CultureInfo.InvariantCulture, $"""
                <h2 style="break-after:avoid">{T("sections." + section.Key)}</h2>
                <p class="meta" style="break-after:avoid">{T("clauses")}: <bdi dir="ltr">{E(string.Join(", ", section.Clauses))}</bdi></p>
                <table><tbody>
                """);
            foreach (var figure in section.Figures)
            {
                html.Append(CultureInfo.InvariantCulture, $"""<tr><td>{T("figures." + figure.Key)}</td><td class="n">{E(Value(figure, format))}</td></tr>""");
            }

            html.Append("</tbody></table>\n");
            if (section.Samples is null)
            {
                html.Append(CultureInfo.InvariantCulture, $"""<p class="meta">{T("samplesHidden")}</p>""");
            }
            else if (section.Samples.Count > 0)
            {
                html.Append(CultureInfo.InvariantCulture, $"""
                    <table style="margin-block-start:6pt"><thead><tr><th>{T("record")}</th><th>{T("state")}</th><th>{T("date")}</th><th>{T("decisions")}</th></tr></thead><tbody>
                    """);
                foreach (var sample in section.Samples)
                {
                    var number = sample.Number is null ? string.Empty : $"<bdi dir=\"ltr\">{E(sample.Number)}</bdi> ";
                    html.Append(CultureInfo.InvariantCulture, $"""
                        <tr><td>{number}<bdi>{E(sample.Title.In(language))}</bdi><div class="meta" style="font-size:8pt">{T("kinds." + sample.Kind)}</div></td><td>{E(State(sample, format))}</td><td>{E(sample.At is { } at ? format.Moment(at) : string.Empty)}</td><td>{string.Join("<br>", sample.Approvals.Select(a => Approval(a, format)))}</td></tr>
                        """);
                }

                html.Append("</tbody></table>\n");
            }
        }
    }

    /// <summary>
    /// "Approved: name, moment — note". The name, the moment and the note are isolated one by one, so a
    /// Latin name does not pull the day of an Arabic date out of place.
    /// </summary>
    private static string Approval(EvidenceApproval approval, ReportFormat format)
    {
        var who = string.Join(format.Language == LocalizedText.Arabic ? "، " : ", ",
            new[] { approval.By, approval.At is { } at ? format.Moment(at) : null }.Where(x => !string.IsNullOrEmpty(x)).Select(x => $"<bdi>{E(x)}</bdi>"));
        return E(Label(format.Language, "actions." + approval.Action)) + (who.Length > 0 ? ": " + who : string.Empty)
            + (string.IsNullOrWhiteSpace(approval.Note) ? string.Empty : $" — <bdi>{E(approval.Note.Trim())}</bdi>");
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}

/// <summary>
/// The Excel workbook of an evidence pack (task Q2): a summary sheet with the period, the clauses and
/// the verification of the audit log, then a sheet per section, right to left in Arabic. Every text is an
/// inline string with formulas neutralised; only counts and measures are numbers. Carries the
/// installation's hidden mark (task F6) like every Excel file Zelvo makes.
/// </summary>
public static class EvidenceWorkbook
{
    /// <summary>The media type of the file.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const int SheetNameLength = 31;

    /// <summary>The workbook of <paramref name="report"/>.</summary>
    /// <param name="report">The evidence.</param>
    /// <param name="format">Language, calendar and digits of its reader.</param>
    /// <param name="organisation">Whose evidence it is.</param>
    /// <param name="subject">The client it is about, or the whole organisation.</param>
    /// <param name="madeAt">When it was made.</param>
    /// <param name="watermark">The installation's watermark, if any.</param>
    public static byte[] Write(EvidenceReport report, ReportFormat format, string organisation, string subject, DateTimeOffset madeAt, string? watermark)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(format);
        var language = format.Language;
        string T(string key) => EvidenceDocument.Label(language, key);
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var sheets = workbook.Workbook.AppendChild(new Sheets());

            List<Row> rows =
            [
                Line(true, ReportTexts.Get(language, "kinds.Evidence")),
                Line(false, organisation),
                Line(false, subject),
                Line(false, ReportTexts.Get(language, "period", ("from", format.Day(report.From)), ("to", format.Day(report.To)))),
                Line(false, ReportTexts.Get(language, "exported", ("date", format.Moment(madeAt)))),
                new Row(),
                Line(true, T("sections.audit")),
                Line(false, EvidenceDocument.Audit(report.Audit, format)),
            ];
            if (report.Audit?.HeadHash is { } hash)
            {
                rows.Add(Line(false, T("headHash"), hash));
            }

            rows.AddRange([new Row(), Line(true, T("section"), T("clauses"))]);
            rows.AddRange(report.Sections.Select(s => Line(false, T("sections." + s.Key), string.Join(", ", s.Clauses))));
            rows.AddRange([new Row(), Line(false, ReportTexts.Get(language, "poweredBy"))]);
            Sheet(workbook, sheets, T("summary"), language, rows, 60, 70);

            foreach (var section in report.Sections)
            {
                rows = [Line(true, T("sections." + section.Key)), Line(false, T("clauses"), string.Join(", ", section.Clauses)), new Row(), Line(true, T("figure"), T("value"), T("unit"))];
                rows.AddRange(section.Figures.Select(f => new Row(Text(T("figures." + f.Key), false), Number(f.Value), Text(T("units." + f.Unit), false))));
                rows.Add(new Row());
                if (section.Samples is null)
                {
                    rows.Add(Line(false, T("samplesHidden")));
                }
                else if (section.Samples.Count > 0)
                {
                    rows.Add(Line(true, T("record"), T("number"), T("kind"), T("state"), T("date"), T("decision"), T("by"), T("at"), T("note")));
                    foreach (var sample in section.Samples)
                    {
                        string[] record = [sample.Title.In(language), sample.Number ?? string.Empty, T("kinds." + sample.Kind), EvidenceDocument.State(sample, format), Moment(sample.At)];
                        rows.AddRange(sample.Approvals.Count == 0 ? [Line(false, record)]
                            : sample.Approvals.Select(a => Line(false, [.. record, T("actions." + a.Action), a.By ?? string.Empty, Moment(a.At), a.Note ?? string.Empty])));
                    }
                }

                Sheet(workbook, sheets, T("sections." + section.Key), language, rows, 50, 24, 24, 24, 26, 26, 26, 26, 60);
            }

            workbook.Workbook.Save();
            if (InstallationMark.Encode(watermark) is { } mark)
            {
                var properties = document.AddCustomFilePropertiesPart();
                properties.Properties = new DocumentFormat.OpenXml.CustomProperties.Properties(
                    new DocumentFormat.OpenXml.CustomProperties.CustomDocumentProperty(new DocumentFormat.OpenXml.VariantTypes.VTLPWSTR(mark))
                    {
                        FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}", PropertyId = 2, Name = InstallationMark.SpreadsheetProperty,
                    });
                properties.Properties.Save();
            }
        }

        return stream.ToArray();

        string Moment(DateTimeOffset? at) => at is { } value ? format.Moment(value) : string.Empty;
    }

    /// <summary>A sheet name Excel accepts: at most 31 characters, none of <c>[ ] : * ? / \</c>.</summary>
    public static string SheetName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var clean = string.Concat(name.Select(c => "[]:*?/\\".Contains(c, StringComparison.Ordinal) ? ' ' : c)).Trim('\'', ' ');
        return clean.Length <= SheetNameLength ? clean : clean[..SheetNameLength].TrimEnd();
    }

    private static void Sheet(WorkbookPart workbook, Sheets sheets, string name, string language, IEnumerable<Row> rows, params double[] widths)
    {
        var part = workbook.AddNewPart<WorksheetPart>();
        var number = 1u;
        var data = new SheetData(rows.Select(r =>
        {
            r.RowIndex = number++;
            return r;
        }));
        part.Worksheet = new Worksheet(
            new SheetViews(new SheetView { WorkbookViewId = 0, RightToLeft = language == LocalizedText.Arabic }),
            new Columns(widths.Select((w, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = w, CustomWidth = true })),
            data);
        sheets.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = (uint)sheets.ChildElements.Count + 1, Name = SheetName(name) });
    }

    private static Row Line(bool bold, params string[] cells) => new(cells.Select(c => Text(c, bold)));

    private static Cell Text(string value, bool bold) => new()
    {
        DataType = CellValues.InlineString, StyleIndex = bold ? 1u : 2u,
        InlineString = new InlineString(new Text(Safe(value)) { Space = SpaceProcessingModeValues.Preserve }),
    };

    private static Cell Number(double? value) => value is { } v
        ? new Cell { DataType = CellValues.Number, StyleIndex = 0, CellValue = new CellValue(v.ToString(CultureInfo.InvariantCulture)) }
        : Text(string.Empty, false);

    // Formulas neutralised like every export, and characters XML cannot hold left out.
    private static string Safe(string value)
    {
        var text = string.Concat(value.Where(c => !char.IsControl(c) || c is '\n'));
        return text.Length > 0 && text[0] is '=' or '+' or '-' or '@' ? "'" + text : text;
    }

    private static Stylesheet Styles() => new(
        new Fonts(new Font(), new Font(new Bold())),
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })),
        new Borders(new Border()),
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true },
            new CellFormat(new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top }) { ApplyAlignment = true }));
}
