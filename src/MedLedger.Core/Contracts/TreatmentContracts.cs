using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record TreatmentUpsertCommand(string Name, decimal Fee);

public sealed record ConsultationTreatmentDraft(Guid? TreatmentId, string Name, decimal Fee);

public interface ITreatmentService
{
    Task<IReadOnlyList<Treatment>> SearchAsync(string? query, bool includeInactive = false, CancellationToken ct = default);
    Task<Result<Treatment>> CreateAsync(TreatmentUpsertCommand cmd, CancellationToken ct = default);
    Task<Result<Treatment>> UpdateAsync(Guid id, TreatmentUpsertCommand cmd, CancellationToken ct = default);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<Result<int>> ExportTreatmentsCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default);
    Task<Result<CsvImportResult>> ImportTreatmentsCsvAsync(string filePath, CancellationToken ct = default);
}
