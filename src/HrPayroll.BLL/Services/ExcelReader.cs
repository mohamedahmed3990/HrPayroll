using System.Globalization;
using ClosedXML.Excel;
using HrPayroll.BLL.Common;

namespace HrPayroll.BLL.Services;

/// <summary>Helpers shared by the Excel importers. Sheets and columns are found by their (normalized) Arabic headers.</summary>
internal static class ExcelReader
{
    /// <summary>First worksheet whose first row contains every required header. Returns header (normalized) to column.</summary>
    public static IXLWorksheet? FindSheet(XLWorkbook wb, string[] required, out Dictionary<string, int> headers)
    {
        var need = required.Select(NameHelper.Normalize).ToArray();
        return FindSheet(wb, map => need.All(map.ContainsKey), out headers);
    }

    /// <summary>First worksheet whose first-row headers satisfy the predicate.</summary>
    public static IXLWorksheet? FindSheet(XLWorkbook wb, Func<Dictionary<string, int>, bool> accept, out Dictionary<string, int> headers)
    {
        foreach (var ws in wb.Worksheets)
        {
            var map = new Dictionary<string, int>();
            var lastCol = ws.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
            for (var c = 1; c <= lastCol; c++)
            {
                var h = NameHelper.Normalize(ws.Cell(1, c).GetString());
                if (h.Length > 0 && !map.ContainsKey(h)) map[h] = c;
            }
            if (accept(map))
            {
                headers = map;
                return ws;
            }
        }
        headers = new Dictionary<string, int>();
        return null;
    }

    public static string ReadCode(IXLCell cell)
    {
        try
        {
            var v = cell.Value;
            if (v.IsNumber)
            {
                var n = v.GetNumber();
                return n == Math.Floor(n) ? n.ToString("0", CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture);
            }
            return cell.GetString().Trim();
        }
        catch { return string.Empty; }
    }

    public static DateTime? ReadDate(IXLCell cell)
    {
        try
        {
            var v = cell.Value;
            if (v.IsDateTime) return v.GetDateTime();
            if (v.IsNumber) return DateTime.FromOADate(v.GetNumber());
            if (v.IsText && DateTime.TryParse(v.GetText(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        }
        catch { /* unreadable cell => treated as invalid by the caller */ }
        return null;
    }

    /// <summary>Blank gives null; unreadable text sets <paramref name="bad"/>.</summary>
    public static decimal? ReadDecimal(IXLCell cell, out bool bad)
    {
        bad = false;
        try
        {
            var v = cell.Value;
            if (v.IsBlank) return null;
            if (v.IsNumber) return (decimal)v.GetNumber();
            if (v.IsText)
            {
                var t = v.GetText().Trim().Replace(",", "");
                if (t.Length == 0) return null;
                if (decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d)) return d;
            }
        }
        catch { /* fall through */ }
        bad = true;
        return null;
    }
}
