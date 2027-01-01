using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record PrescriptionItemDraft(
    Guid? Id,
    Guid? MedicineId,
    string MedicineName,
    string Unit,
    string DispensingSource,
    string? Dosage,
    string? Frequency,
    string? Route,
    string? Duration,
    string? Instructions,
    decimal QuantityPrescribed,
    decimal QuantityDispensed);

public sealed record SaveConsultationCommand(
    string? VitalsJson,
    string? ChiefComplaint,
    string? DiagnosisSummary,
    string? ClinicalNotes,
    string? FollowUpDate,
    decimal? ConsultationFee,
    decimal? MedicineCharge,
    decimal DiscountAmount,
    string? PaymentStatus,
    string? PaymentMode,
    IReadOnlyList<PrescriptionItemDraft> Items,
    string? TreatmentsJson = null,
    IReadOnlyList<ConsultationTreatmentDraft>? Treatments = null,
    string? VisitType = null,
    Guid? FollowUpOfConsultationId = null);

public sealed record StockDelta(Guid MedicineId, string MedicineName, decimal Deducted, decimal NewBalance, string StockStatus);
public sealed record FinalizeConsultationResult(Consultation Consultation, IReadOnlyList<StockDelta> StockDeltas);

public interface IConsultationService
{
    Task<Result<Consultation>> GetOrCreateDraftAsync(Guid appointmentId, CancellationToken ct = default);
    Task<Result<Consultation>> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Result<Consultation>> SaveDraftAsync(Guid id, SaveConsultationCommand cmd, CancellationToken ct = default);
    Task<Result> DiscardDraftAsync(Guid id, CancellationToken ct = default);
    Task<Result<FinalizeConsultationResult>> FinalizeAsync(Guid id, SaveConsultationCommand cmd, CancellationToken ct = default);
    Task<Result<ConsultationAddendum>> AddAddendumAsync(Guid consultationId, string noteText, CancellationToken ct = default);
    Task<Result<Consultation>> UpdatePaymentAsync(Guid consultationId, string paymentStatus, string? paymentMode = null, decimal? consultationFee = null, decimal? medicineCharge = null, decimal? discountAmount = null, CancellationToken ct = default, IReadOnlyList<ConsultationTreatmentDraft>? treatmentFees = null);
    Task<IReadOnlyList<string>> GetExternalMedicineNamesAsync(CancellationToken ct = default);
}
