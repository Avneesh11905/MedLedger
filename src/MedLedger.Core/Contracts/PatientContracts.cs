using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record PatientUpsertCommand(
    string FullName,
    string? DateOfBirth,
    bool IsDobEstimated,
    string Sex,
    string? BloodGroup,
    string PhoneE164,
    string? AlternatePhone,
    string? Email,
    string? Address,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string? Allergies,
    string? ChronicConditions,
    string? MedicalNotes,
    string PreferredChannel,
    bool EmailOptIn);

public sealed record PatientCreateResult(Patient Patient, bool DuplicateWarning, string? WarningMessage);

public interface IPatientService
{
    Task<PagedResult<Patient>> SearchAsync(string? query, int page = 1, int pageSize = 25, bool includeInactive = false, CancellationToken ct = default);
    Task<Result<Patient>> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Result<PatientCreateResult>> CreateAsync(PatientUpsertCommand cmd, CancellationToken ct = default);
    Task<Result<Patient>> UpdateAsync(Guid id, PatientUpsertCommand cmd, CancellationToken ct = default);
    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<Result<IReadOnlyList<Consultation>>> GetHistoryAsync(Guid patientId, CancellationToken ct = default);
    Task<IReadOnlySet<Guid>> GetPatientsWithUnpaidConsultationsAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, (long AmountMinor, string CurrencyCode)>> GetUnpaidBalancesByPatientAsync(CancellationToken ct = default);
    Task<Result<int>> ExportPatientsCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default);
    Task<Result<CsvImportResult>> ImportPatientsCsvAsync(string filePath, CancellationToken ct = default);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);
}
