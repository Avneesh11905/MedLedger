using System.Globalization;

namespace MedLedger.SharedKernel;

public static class FollowUpRules
{
    public static int ParseWindowDays(string? raw, int defaultDays = 7)
        => int.TryParse(raw, out var parsed) ? Math.Max(0, parsed) : defaultDays;

    public static bool IsWithinFollowUpWindow(string? lastFinalizedAtUtc, string? lastFollowUpDate, int windowDays, DateOnly? referenceLocalDate = null)
    {
        if (windowDays <= 0 || string.IsNullOrWhiteSpace(lastFinalizedAtUtc))
            return false;

        var today = referenceLocalDate ?? DateOnly.FromDateTime(DateTime.Now);
        var lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(lastFinalizedAtUtc), TimeZoneInfo.Local).DateTime);
        var withinWindow = (today.DayNumber - lastDate.DayNumber) <= windowDays;
        var withinScheduledFollowUp = DateOnly.TryParse(lastFollowUpDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var planned)
                                      && today <= planned;

        return withinWindow || withinScheduledFollowUp;
    }

    public static string NormalizeVisitType(string? raw)
        => string.Equals(raw, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase) ? "FOLLOW_UP" : "FIRST_VISIT";
}
