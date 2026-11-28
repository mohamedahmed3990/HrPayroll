using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;

namespace HrPayroll.BLL.Services;

/// <summary>Writes any <see cref="ReportDto"/> to Excel. Texts are localized by the caller-supplied translator.</summary>
public static class ReportExporter
{
    public static byte[] ToExcel(ReportDto report, Func<string, object?, string> translate, bool rightToLeft = false)
    {
        string Text(object? value) => value switch
        {
            Key k => translate(k.Resource, k.Arg),
            null => string.Empty,
            _ => value.ToString() ?? string.Empty
        };

        using var wb = new XLWorkbook();
        var title = Text(report.Title);
        var ws = wb.AddWorksheet(SheetName(title));
        ws.RightToLeft = rightToLeft;

        var row = 1;
        ws.Cell(row, 1).Value = title;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 14;
        row++;
        if (report.Month.HasValue && report.Year.HasValue)
        {
            ws.Cell(row, 1).Value = $"{translate($"Month.{report.Month}", null)} {report.Year}";
            if (report.Status.HasValue) ws.Cell(row, 2).Value = translate($"PStatus.{report.Status}", null);
            row++;
        }
        else if (report.Year.HasValue)
        {
            ws.Cell(row, 1).Value = report.Year.Value;
            row++;
        }
        row++;

        foreach (var section in report.Sections.Where(s => s.Rows.Count > 0))
        {
            if (section.Title != null)
            {
                ws.Cell(row, 1).Value = Text(section.Title);
                ws.Cell(row, 1).Style.Font.Bold = true;
                row++;
            }
            for (var c = 0; c < section.Columns.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = Text(section.Columns[c].Header);
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EEF4");
            }
            row++;

            foreach (var r in section.Rows)
            {
                for (var c = 0; c < r.Cells.Count; c++)
                {
                    var cell = ws.Cell(row, c + 1);
                    switch (r.Cells[c])
                    {
                        case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.00;[Red]-#,##0.00"; break;
                        case int i: cell.Value = i; cell.Style.NumberFormat.Format = "#,##0"; break;
                        case Pct p: cell.Value = p.Value / 100m; cell.Style.NumberFormat.Format = "0.0%"; break;
                        default: cell.Value = Text(r.Cells[c]); break;
                    }
                    if (r.IsTotal) cell.Style.Font.Bold = true;
                }
                if (r.IsTotal) ws.Range(row, 1, row, Math.Max(1, r.Cells.Count)).Style.Border.TopBorder = XLBorderStyleValues.Thin;
                row++;
            }
            row++;
        }

        foreach (var note in report.Notes)
        {
            ws.Cell(row, 1).Value = translate(note.Resource, note.Arg);
            ws.Cell(row, 1).Style.Font.Italic = true;
            row++;
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Excel sheet names are limited to 31 characters and cannot contain : \ / ? * [ ]</summary>
    private static string SheetName(string title)
    {
        var clean = new string(title.Where(ch => !":\\/?*[]".Contains(ch)).ToArray()).Trim();
        if (clean.Length == 0) clean = "Report";
        return clean.Length > 31 ? clean[..31] : clean;
    }
}
