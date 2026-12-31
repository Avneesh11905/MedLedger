using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record BackupEntry(string FullPath, string FileName, DateTime CreatedLocal, long SizeBytes);

public interface IBackupService
{
    Task<Result<string>> CreateBackupZipAsync(string destZipPath, CancellationToken ct = default);
    Task<Result> RestoreBackupZipAsync(string zipPath, CancellationToken ct = default);
    Task<Result<string?>> RunDailyAutoBackupAsync(CancellationToken ct = default);
    IReadOnlyList<BackupEntry> ListRecentBackups(string? customFolder = null);
}
