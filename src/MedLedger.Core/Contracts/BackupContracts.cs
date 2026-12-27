using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public interface IBackupService
{
    Task<Result<string>> CreateBackupZipAsync(string destZipPath, CancellationToken ct = default);
    Task<Result> RestoreBackupZipAsync(string zipPath, CancellationToken ct = default);
}
