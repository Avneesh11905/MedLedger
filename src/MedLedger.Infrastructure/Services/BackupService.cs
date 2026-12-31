using System.IO.Compression;
using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Services;

public sealed class BackupService(
    MedLedgerDbContext db,
    IAppPaths paths,
    ISettingsService settings,
    ILogger<BackupService> logger) : IBackupService
{
    public async Task<Result<string>> CreateBackupZipAsync(string destZipPath, CancellationToken ct = default)
    {
        var tempDbCopy = Path.Combine(Path.GetTempPath(), $"medledger-backup-{Guid.NewGuid():N}.db");
        try
        {
            // Safe SQLite online backup API
            await MedLedgerDbContext.CopyOnlineBackupAsync(paths.DatabasePath, tempDbCopy, ct);

            if (File.Exists(destZipPath)) File.Delete(destZipPath);
            using (var zip = ZipFile.Open(destZipPath, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(tempDbCopy, "data/medledger.db");
                AddDirectoryToZip(zip, paths.ReportsDirectory, "reports");
                AddDirectoryToZip(zip, paths.AssetsDirectory, "assets");
            }

            var now = UtcTime.NowUtc();
            await settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.LastBackupAt] = now }, ct);
            var author = await CounterHelper.GetAuthorFallbackAsync(db, null, ct);
            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                AuthorName = author,
                Action = "BACKUP_CREATED",
                EntityType = "backup",
                EntityId = Guid.Empty,
                DiffJson = JsonSerializer.Serialize(new { file = Path.GetFileName(destZipPath) }),
                CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Backup created successfully.");
            return Result<string>.Success(destZipPath);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Backup failed.");
            return Result<string>.Failure("BACKUP_FAILED", ex.Message);
        }
        finally
        {
            if (File.Exists(tempDbCopy)) File.Delete(tempDbCopy);
        }
    }

    public async Task<Result> RestoreBackupZipAsync(string zipPath, CancellationToken ct = default)
    {
        if (!File.Exists(zipPath))
            return Result.Failure("NOT_FOUND", "Backup zip file not found.");

        try
        {
            using (var check = ZipFile.OpenRead(zipPath))
            {
                if (check.GetEntry("data/medledger.db") is null)
                    return Result.Failure("INVALID_BACKUP", "Backup does not contain data/medledger.db.");
            }

            // Save pre-restore safety backup first
            var safetyPath = Path.Combine(paths.RootDirectory, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            var safetyResult = await CreateBackupZipAsync(safetyPath, ct);
            if (!safetyResult.IsSuccess)
                return Result.Failure("SAFETY_BACKUP_FAILED", $"Restore aborted because safety backup failed: {safetyResult.Error?.Message}");

            await db.Database.CloseConnectionAsync();
            SqliteConnection.ClearAllPools();

            foreach (var sidecar in new[] { paths.DatabasePath + "-wal", paths.DatabasePath + "-shm" })
            {
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var dest = paths.ResolveRelative(entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }

            await db.MigrateWithBackupAsync(paths.DatabasePath, Path.Combine(paths.RootDirectory, "backups"), ct);
            logger.LogInformation("Backup restored successfully.");
            return Result.Success();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Backup restore failed.");
            return Result.Failure("RESTORE_FAILED", ex.Message);
        }
    }

    public async Task<Result<string?>> RunDailyAutoBackupAsync(CancellationToken ct = default)
    {
        const int maxKeep = 14;
        try
        {
            var autoDir = Path.Combine(paths.RootDirectory, "backups");
            Directory.CreateDirectory(autoDir);
            var todayName = $"auto-backup-{DateTime.Now:yyyy-MM-dd}.zip";
            var todayPath = Path.Combine(autoDir, todayName);

            string? createdPath = null;
            if (!File.Exists(todayPath))
            {
                var res = await CreateBackupZipAsync(todayPath, ct);
                if (!res.IsSuccess)
                    return Result<string?>.Failure(res.Error!.Code, res.Error.Message);
                createdPath = todayPath;
                PruneOldAutoBackups(autoDir, maxKeep);
            }

            // Mirror to optional user-chosen cloud/external folder (OneDrive, Google Drive, USB, etc.).
            var customFolder = await settings.GetAsync(SettingsKeys.AutoBackupFolder, "", ct);
            if (!string.IsNullOrWhiteSpace(customFolder) && Directory.Exists(customFolder))
            {
                var mirrorPath = Path.Combine(customFolder, todayName);
                if (!File.Exists(mirrorPath) && File.Exists(todayPath))
                {
                    File.Copy(todayPath, mirrorPath, overwrite: false);
                    PruneOldAutoBackups(customFolder, maxKeep);
                }
            }

            return Result<string?>.Success(createdPath);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Daily auto-backup failed.");
            return Result<string?>.Failure("AUTO_BACKUP_FAILED", ex.Message);
        }
    }

    public IReadOnlyList<BackupEntry> ListRecentBackups(string? customFolder = null)
    {
        var folders = new List<string> { Path.Combine(paths.RootDirectory, "backups") };
        if (!string.IsNullOrWhiteSpace(customFolder) && Directory.Exists(customFolder)
            && !string.Equals(Path.GetFullPath(customFolder), Path.GetFullPath(folders[0]), StringComparison.OrdinalIgnoreCase))
        {
            folders.Add(customFolder);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<BackupEntry>();
        foreach (var dir in folders)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.zip"))
            {
                var info = new FileInfo(file);
                if (!seen.Add(info.Name)) continue;
                entries.Add(new BackupEntry(info.FullName, info.Name, info.LastWriteTime, info.Length));
            }
        }

        return entries.OrderByDescending(e => e.CreatedLocal).Take(20).ToList();
    }

    private static void PruneOldAutoBackups(string directory, int maxKeep)
    {
        try
        {
            var old = Directory.EnumerateFiles(directory, "auto-backup-*.zip")
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(maxKeep)
                .ToList();
            foreach (var f in old)
                f.Delete();
        }
        catch { }
    }

    private static void AddDirectoryToZip(ZipArchive zip, string sourceDir, string entryPrefix)
    {
        if (!Directory.Exists(sourceDir)) return;
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            zip.CreateEntryFromFile(file, $"{entryPrefix}/{rel}");
        }
    }
}
