using System.Globalization;

namespace MedLedger.SharedKernel;

public static class FlexibleDateParser
{
    public const string DisplayFormat = "dd-MM-yyyy";

    private static readonly string[] DayFirstFormats =
    [
        "d-M-yyyy", "dd-MM-yyyy", "d-MM-yyyy", "dd-M-yyyy",
        "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy",
        "d-MMM-yyyy", "dd-MMM-yyyy", "d-MMMM-yyyy", "dd-MMMM-yyyy",
        "ddMMyyyy"
    ];

    private static readonly string[] TwoDigitYearFormats =
    [
        "d-M-yy", "dd-MM-yy", "d-MM-yy", "dd-M-yy",
        "d MMM yy", "dd MMM yy", "d-MMM-yy", "dd-MMM-yy",
        "ddMMyy"
    ];

    private static readonly string[] IsoFormats =
    [
        "yyyy-M-d", "yyyy-MM-dd", "yyyy-MM-d", "yyyy-M-dd"
    ];

    public static string FormatDisplay(DateOnly date)
        => date.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string FormatIso(DateOnly date)
        => date.ToString(UtcTime.DateOnlyFormat, CultureInfo.InvariantCulture);

    public static bool TryParseDob(string? input, out DateOnly date, out bool isEstimated, DateOnly? todayOverride = null)
    {
        date = default;
        isEstimated = false;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        var trimmed = input.Trim();

        // Plain integer age (0-130)
        if (trimmed.Length <= 3 && trimmed.All(char.IsDigit) && int.TryParse(trimmed, out var age) && age is >= 0 and <= 130)
        {
            date = new DateOnly(today.Year - age, 1, 1);
            isEstimated = true;
            return true;
        }

        // Normalize common separators (/, ., comma, repeated spaces)
        var normalized = string.Join(' ', trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        var dashNormalized = normalized
            .Replace('/', '-')
            .Replace('.', '-')
            .Replace(", ", "-")
            .Replace(",", "-");

        // Collapse spaces around dashes (e.g., "11 / 9 / 05" -> "11-9-05")
        while (dashNormalized.Contains(" -")) dashNormalized = dashNormalized.Replace(" -", "-");
        while (dashNormalized.Contains("- ")) dashNormalized = dashNormalized.Replace("- ", "-");

        // Space-separated numeric parts (e.g., "11 9 05" -> "11-9-05")
        var spaceParts = normalized.Split(' ');
        if (spaceParts.Length == 3 && spaceParts.All(p => p.All(char.IsDigit)))
            dashNormalized = string.Join('-', spaceParts);

        DateOnly parsed = default;
        var ok = DateOnly.TryParseExact(dashNormalized, IsoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
              || DateOnly.TryParseExact(dashNormalized, DayFirstFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
              || DateOnly.TryParseExact(normalized, DayFirstFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);

        if (!ok)
        {
            var twoDigit = DateOnly.TryParseExact(dashNormalized, TwoDigitYearFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                        || DateOnly.TryParseExact(normalized, TwoDigitYearFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
            if (!twoDigit)
                return false;

            // Pivot two-digit years cleanly relative to today (e.g., in 2026: 05 -> 2005, 26 -> 2026, 27 -> 1927)
            if (parsed.Year > today.Year)
                parsed = new DateOnly(parsed.Year - 100, parsed.Month, parsed.Day);
        }

        if (parsed.Year < 1900 || parsed > today)
            return false;

        date = parsed;
        return true;
    }
}
