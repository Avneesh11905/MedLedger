using MedLedger.SharedKernel;

namespace MedLedger.Desktop.Helpers;

internal static class AppointmentTiming
{
    public static string? GetOverdueLabel(string status, string scheduledEndUtc, DateTimeOffset? nowUtc = null)
    {
        if (status is not ("SCHEDULED" or "CONFIRMED"))
            return null;

        var endUtc = UtcTime.ParseUtc(scheduledEndUtc);
        var elapsed = (nowUtc ?? DateTimeOffset.UtcNow) - endUtc;
        if (elapsed <= TimeSpan.Zero)
            return null;

        if (elapsed.TotalDays >= 1)
            return $"OVERDUE {(int)elapsed.TotalDays}d+";
        if (elapsed.TotalHours >= 1)
            return $"OVERDUE {(int)elapsed.TotalHours}h {elapsed.Minutes}m";
        var mins = Math.Max(1, (int)elapsed.TotalMinutes);
        return $"OVERDUE {mins}m";
    }
}
