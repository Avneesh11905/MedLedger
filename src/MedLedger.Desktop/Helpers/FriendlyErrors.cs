using System.Net.Sockets;
using Microsoft.Data.Sqlite;

namespace MedLedger.Desktop.Helpers;

public static class FriendlyErrors
{
    public static string Describe(Exception ex, string context)
    {
        var inner = Unwrap(ex);

        if (inner is SqliteException sqlEx)
        {
            return sqlEx.SqliteErrorCode switch
            {
                5 or 6 => "MedLedger couldn't save right now because the clinic data is busy. Close any other open copy of MedLedger and try again.",
                13 => "Your computer appears to be out of storage space. Free up some disk space and try again.",
                11 or 26 => "The clinic data file could not be read properly. Your automatic backups are safe — click Save Support Bundle below (or go to Settings → Help → Export Support Bundle).",
                _ => $"Couldn't access clinic data while {context}. Please try again, or click Save Support Bundle below (or go to Settings → Help → Export Support Bundle) if this keeps happening."
            };
        }

        if (inner is IOException ioEx)
        {
            var msg = ioEx.Message ?? "";
            if (msg.Contains("being used by another process", StringComparison.OrdinalIgnoreCase))
                return $"A file needed while {context} is open in another app. Close it and try again.";
            if (msg.Contains("not enough space", StringComparison.OrdinalIgnoreCase) || msg.Contains("disk full", StringComparison.OrdinalIgnoreCase))
                return "Your computer appears to be out of storage space. Free up some disk space and try again.";
            return $"Couldn't read or save a file while {context}. Check folder permissions and try again.";
        }

        if (inner is UnauthorizedAccessException)
            return $"Windows didn't allow access to a file while {context}. Try choosing a different folder (like Documents or Desktop).";

        if (inner is HttpRequestException or SocketException or TimeoutException or TaskCanceledException)
            return $"Couldn't connect while {context}. Check your internet connection and try again.";

        if (inner is FormatException)
            return $"A saved date or number couldn't be read while {context}. Please check your recent entries, or click Save Support Bundle below (or go to Settings → Help → Export Support Bundle).";

        var text = inner.Message ?? "";
        if (text.Contains("SMTP", StringComparison.OrdinalIgnoreCase) || text.Contains("authentication", StringComparison.OrdinalIgnoreCase))
            return "Couldn't send the email. Check your mail server, email address, and password in Settings.";

        return $"Something unexpected happened while {context}. Please try again, or click Save Support Bundle below (or go to Settings → Help → Export Support Bundle) if this keeps happening.";
    }

    public static string DescribeAndLog(Exception ex, string context, string? logsDirectory = null)
    {
        SupportBundle.WriteCrashLog(ex, context, logsDirectory);
        return Describe(ex, context);
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is AggregateException { InnerExceptions.Count: 1 } agg)
            ex = agg.InnerExceptions[0];
        return ex;
    }
}
