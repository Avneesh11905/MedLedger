using System.Globalization;
using System.Text;

namespace MedLedger.Infrastructure.Services;

internal static class CsvHelper
{
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    public static List<List<string>> Parse(string content)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(ch);
            }
            else if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                field.Append(ch);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    public static Dictionary<string, int> BuildHeaderMap(IReadOnlyList<string> headerRow)
    {
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headerRow.Count; i++)
        {
            var h = headerRow[i].Trim().TrimStart('\uFEFF');
            if (!string.IsNullOrWhiteSpace(h) && !headers.ContainsKey(h))
                headers[h] = i;
        }
        return headers;
    }

    public static string? Col(IReadOnlyList<string> row, Dictionary<string, int> headers, string name)
        => headers.TryGetValue(name, out var idx) && idx < row.Count && !string.IsNullOrWhiteSpace(row[idx])
            ? row[idx].Trim()
            : null;

    public static bool ParseBool(string? raw, bool fallback = false)
        => raw is null ? fallback : raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1" || raw.Equals("yes", StringComparison.OrdinalIgnoreCase);

    public static bool TryParseDecimal(string? raw, out decimal value)
        => decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    public static string FormatDecimal(decimal value)
        => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string FormatMoney(long minorUnits)
        => (minorUnits / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    public static async Task WriteFileAsync(string filePath, string content, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(filePath, content, Encoding.UTF8, ct);
    }
}
