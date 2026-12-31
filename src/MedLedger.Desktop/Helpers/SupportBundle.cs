using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using MedLedger.Core.Ports;
using Microsoft.Data.Sqlite;

namespace MedLedger.Desktop.Helpers;

public static class SupportBundle
{
    private const long MaxTotalLogBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan LogRetention = TimeSpan.FromDays(7);

    public static string GetDefaultLogsDirectory()
    {
#if DEBUG
        const string folderName = "MedLedger-Dev";
#else
        const string folderName = "MedLedger";
#endif
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            folderName,
            "logs");
    }

    public static string? WriteCrashLog(Exception ex, string stage, string? logsDirectory = null)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(logsDirectory) ? GetDefaultLogsDirectory() : logsDirectory;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"error-{DateTime.Now:yyyy-MM-dd}.log");
            var entry = new StringBuilder()
                .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{stage}] {ex.GetType().FullName}: {ex.Message}")
                .AppendLine(ex.ToString())
                .AppendLine(new string('-', 60))
                .ToString();
            File.AppendAllText(file, entry);
            return file;
        }
        catch
        {
            return null;
        }
    }

    public static string BuildSummary(IAppPaths? paths, Exception? lastError = null)
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        var sb = new StringBuilder();
        sb.AppendLine("MedLedger Support Summary");
        sb.AppendLine("=========================");
        sb.AppendLine($"Generated:   {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({TimeZoneInfo.Local.Id})");
        sb.AppendLine($"App Version: {version}");
        sb.AppendLine($"OS:          {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET:        {RuntimeInformation.FrameworkDescription}");

        if (paths is not null)
        {
            var dbPath = paths.DatabasePath;
            if (File.Exists(dbPath))
            {
                var info = new FileInfo(dbPath);
                sb.AppendLine($"Database:    Present ({info.Length:N0} bytes)");
                sb.AppendLine($"DB Check:    {RunQuickCheck(dbPath)}");
            }
            else
            {
                sb.AppendLine("Database:    Not found");
            }
        }

        if (lastError is not null)
        {
            sb.AppendLine();
            sb.AppendLine("Last Error");
            sb.AppendLine("----------");
            sb.AppendLine($"{lastError.GetType().FullName}: {lastError.Message}");
            sb.AppendLine(lastError.StackTrace);
        }

        return sb.ToString();
    }

    public static async Task<string> ExportBundleAsync(IAppPaths paths, string destinationZipPath, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(destinationZipPath))
            File.Delete(destinationZipPath);

        var summary = BuildSummary(paths);
        await Task.Run(() =>
        {
            using var zip = ZipFile.Open(destinationZipPath, ZipArchiveMode.Create);

            var infoEntry = zip.CreateEntry("support-info.txt", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(infoEntry.Open(), Encoding.UTF8))
                writer.Write(summary);

            if (!Directory.Exists(paths.LogsDirectory))
                return;

            var cutoff = DateTime.UtcNow - LogRetention;
            var logFiles = Directory.EnumerateFiles(paths.LogsDirectory, "*.log")
                .Select(p => new FileInfo(p))
                .Where(f => f.LastWriteTimeUtc >= cutoff)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            long total = 0;
            foreach (var f in logFiles)
            {
                ct.ThrowIfCancellationRequested();
                if (total + f.Length > MaxTotalLogBytes)
                    break;

                try
                {
                    var entry = zip.CreateEntry($"logs/{f.Name}", CompressionLevel.Optimal);
                    using var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var dst = entry.Open();
                    src.CopyTo(dst);
                    total += f.Length;
                }
                catch
                {
                    // Skip unreadable log files rather than failing the whole bundle.
                }
            }
        }, ct);

        return destinationZipPath;
    }

    private static string RunQuickCheck(string dbPath)
    {
        try
        {
            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();
            using var conn = new SqliteConnection(connStr);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var result = cmd.ExecuteScalar()?.ToString();
            return string.IsNullOrWhiteSpace(result) ? "Unknown" : result;
        }
        catch (Exception ex)
        {
            return $"Check failed ({ex.GetType().Name})";
        }
    }
}
