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
            await using (var src = new SqliteConnection($"Data Source={paths.DatabasePath};Pooling=False"))
            await using (var dst = new SqliteConnection($"Data Source={tempDbCopy};Pooling=False"))
            {
                await src.OpenAsync(ct);
                await dst.OpenAsync(ct);
                src.BackupDatabase(dst);
                SqliteConnection.ClearPool(dst);
                SqliteConnection.ClearPool(src);
            }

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
            await CreateBackupZipAsync(safetyPath, ct);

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
