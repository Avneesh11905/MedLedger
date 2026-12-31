using System.Globalization;
using ClosedXML.Excel;

namespace MedLedger.Infrastructure.Services;

public static class ExcelHelper
{
    public static bool IsExcelPath(string filePath)
        => filePath.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

    public static void WriteWorkbook(
        string filePath,
        string sheetName,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string?>> rows,
        IReadOnlySet<string>? requiredHeaders = null,
        IReadOnlySet<string>? textColumns = null)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheetName);

        for (var c = 0; c < headers.Count; c++)
        {
            var header = headers[c];
            var cell = ws.Cell(1, c + 1);
            cell.Value = header;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = requiredHeaders?.Contains(header) == true
                ? XLColor.FromHtml("#0D9488")
                : XLColor.FromHtml("#334155");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }
        ws.Row(1).Height = 24;

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (var c = 0; c < headers.Count && c < row.Count; c++)
            {
                var cell = ws.Cell(r + 2, c + 1);
                var val = row[c] ?? "";
                if (textColumns?.Contains(headers[c]) == true)
                    cell.Style.NumberFormat.Format = "@";
                cell.Value = val;
            }
        }

        // Format extra blank rows as text for phone/SKU/date columns so Excel doesn't mangle typed data.
        if (textColumns is not null)
        {
            for (var c = 0; c < headers.Count; c++)
            {
                if (textColumns.Contains(headers[c]))
                    ws.Column(c + 1).Style.NumberFormat.Format = "@";
            }
        }

        ws.SheetView.FreezeRows(1);
        ws.Columns(1, headers.Count).AdjustToContents(1, Math.Max(2, rows.Count + 1), 12, 42);
        wb.SaveAs(filePath);
    }

    public static List<List<string>> ReadRows(string filePath)
    {
        var result = new List<List<string>>();
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var wb = new XLWorkbook(fs);
        var ws = wb.Worksheets.FirstOrDefault();
        if (ws is null) return result;

        var used = ws.RangeUsed();
        if (used is null) return result;

        var colCount = used.ColumnCount();
        foreach (var row in used.Rows())
        {
            var cells = new List<string>(colCount);
            var anyNonEmpty = false;
            for (var c = 1; c <= colCount; c++)
            {
                var cell = row.Cell(c);
                string text;
                if (cell.DataType == XLDataType.DateTime)
                    text = cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                else if (cell.DataType == XLDataType.Number)
                    text = cell.GetDouble().ToString("0.######", CultureInfo.InvariantCulture);
                else if (cell.DataType == XLDataType.Boolean)
                    text = cell.GetBoolean() ? "true" : "false";
                else
                    text = cell.GetFormattedString().Trim();

                if (!string.IsNullOrEmpty(text))
                    anyNonEmpty = true;
                cells.Add(text);
            }

            if (anyNonEmpty)
                result.Add(cells);
        }

        return result;
    }

    public static List<List<string>> ReadTabularFile(string filePath)
        => IsExcelPath(filePath)
            ? ReadRows(filePath)
            : CsvHelper.Parse(File.ReadAllText(filePath));
}
