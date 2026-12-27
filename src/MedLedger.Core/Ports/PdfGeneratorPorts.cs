namespace MedLedger.Core.Ports;

public sealed record PdfPrescriptionLine(
    string MedicineName,
    string Dosage,
    string Route,
    string Frequency,
    string Duration,
    string QuantityText,
    string Instructions);

public sealed record PdfAddendumLine(string AuthorName, string CreatedAtLocal, string NoteText);

public sealed record ConsultationPdfModel(
    string ReportCode,
    string PaperSize,
    string ClinicName,
    string? ClinicAddress,
    string? ClinicPhone,
    string? ClinicRegNo,
    string? ClinicLogoAbsPath,
    string DoctorName,
    string? DoctorQualification,
    string? DoctorRegNo,
    string? DoctorPhone,
    string PatientCode,
    string PatientName,
    string AgeSexText,
    string VisitDateLocal,
    string? VitalsSummary,
    string? ChiefComplaint,
    string? DiagnosisSummary,
    string? ClinicalNotes,
    string? FollowUpDate,
    IReadOnlyList<PdfPrescriptionLine> InClinicItems,
    IReadOnlyList<PdfPrescriptionLine> ExternalItems,
    IReadOnlyList<PdfAddendumLine> Addendums,
    string GeneratedAtLocal,
    string? BillingSummaryText = null);

public sealed record HistoryVisitPdfSection(
    string VisitDateLocal,
    string Diagnosis,
    string ChiefComplaint,
    string VitalsSummary,
    string ClinicalNotes,
    string FollowUpDate,
    string BillingSummary,
    IReadOnlyList<PdfPrescriptionLine> InClinicItems,
    IReadOnlyList<PdfPrescriptionLine> ExternalItems,
    IReadOnlyList<PdfAddendumLine> Addendums);

public sealed record PatientHistoryPdfModel(
    string ClinicName,
    string? ClinicAddress,
    string? ClinicPhone,
    string? ClinicRegNo,
    string DoctorName,
    string? DoctorQualification,
    string PatientCode,
    string PatientName,
    string DemographicsLine,
    string PhoneLine,
    string AddressLine,
    string EmergencyContactLine,
    string Allergies,
    string ChronicConditions,
    string MedicalNotes,
    IReadOnlyList<HistoryVisitPdfSection> Visits,
    string GeneratedAtLocal,
    string? ClinicLogoAbsPath = null);

public sealed record AnalyticsPdfModel(
    string Title,
    string DateRangeText,
    string ClinicName,
    IReadOnlyList<(string Label, string Value)> Kpis,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string GeneratedAtLocal,
    string? ClinicLogoAbsPath = null);

public sealed record PdfInvoiceLine(
    string Description,
    string Quantity,
    string UnitPrice,
    string Amount);

public sealed record InvoicePdfModel(
    string InvoiceNumber,
    string PaperSize,
    string ClinicName,
    string? ClinicAddress,
    string? ClinicPhone,
    string? ClinicRegNo,
    string? ClinicLogoAbsPath,
    string DoctorName,
    string? DoctorQualification,
    string? DoctorRegNo,
    string PatientCode,
    string PatientName,
    string? PatientPhone,
    string VisitDateLocal,
    string CurrencyCode,
    IReadOnlyList<PdfInvoiceLine> Lines,
    string SubtotalText,
    string DiscountText,
    string TotalText,
    string PaymentStatus,
    string? PaymentMode,
    string? PaidAtLocal,
    string GeneratedAtLocal);

public interface IPdfGenerator
{
    byte[] GenerateConsultationPdf(ConsultationPdfModel model);
    byte[] GenerateInvoicePdf(InvoicePdfModel model);
    byte[] GenerateAnalyticsPdf(AnalyticsPdfModel model);
    byte[] GeneratePatientHistoryPdf(PatientHistoryPdfModel model);
}
