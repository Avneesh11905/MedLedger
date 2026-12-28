using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public interface IReportPdfService
{
    Task<Result<ClinicalReport>> GeneratePdfAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default);
    Task<Result<IReadOnlyList<byte[]>>> PreviewReportAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default);
    Task<Result<string>> GenerateInvoicePdfAsync(Guid consultationId, string paperSize = "A4", string? destPath = null, CancellationToken ct = default);
    Task<Result<IReadOnlyList<byte[]>>> PreviewInvoiceAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default);
    Task<IReadOnlyList<ClinicalReport>> GetByConsultationAsync(Guid consultationId, CancellationToken ct = default);
    Task<IReadOnlyList<ClinicalReport>> GetByPatientAsync(Guid patientId, CancellationToken ct = default);
    Task<Result<string>> GetAbsolutePathAsync(Guid reportId, CancellationToken ct = default);
    Task<Result> DeleteReportAsync(Guid reportId, CancellationToken ct = default);
    Task<Result<NotificationOutbox>> EmailPdfAsync(Guid reportId, string toEmail, CancellationToken ct = default);
}
