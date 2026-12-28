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
    string? BillingSummaryText = null,
    IReadOnlyList<string>? Treatments = null,
    IReadOnlyList<PdfPrescriptionLine>? AllPrescriptions = null);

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
    IReadOnlyList<PdfAddendumLine> Addendums,
    string? TreatmentsSummary = null);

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

public sealed record AnalyticsPdfKpi(
    string Label,
    string Value,
    string? Subtext = null,
    string? AccentHex = null);

public sealed record AnalyticsPdfBarItem(
    string Label,
    decimal Value,
    string ValueText,
    string ColorHex);

public sealed record AnalyticsPdfChart(
    string Title,
    string Subtitle,
    IReadOnlyList<AnalyticsPdfBarItem> Items,
    bool IsLineChart = false,
    string EmptyText = "No data recorded for this period.");

public sealed record AnalyticsPdfTableSection(
    string Title,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string EmptyText = "No records found for this period.",
    IReadOnlyList<float>? ColumnWeights = null,
    IReadOnlyList<bool>? RightAlignColumns = null,
    string? FooterNote = null);

public sealed record AnalyticsPdfModel(
    string Title,
    string DateRangeText,
    string ClinicName,
    IReadOnlyList<AnalyticsPdfKpi> Kpis,
    IReadOnlyList<AnalyticsPdfTableSection> Sections,
    string GeneratedAtLocal,
    string? ClinicLogoAbsPath = null,
    string? ClinicAddress = null,
    string? ClinicPhone = null,
    string? ClinicRegNo = null,
    string? Subtitle = null,
    IReadOnlyList<string>? Insights = null,
    IReadOnlyList<AnalyticsPdfChart>? Charts = null);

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
    IReadOnlyList<byte[]> RenderConsultationPreviewPages(ConsultationPdfModel model);
    byte[] GenerateInvoicePdf(InvoicePdfModel model);
    IReadOnlyList<byte[]> RenderInvoicePreviewPages(InvoicePdfModel model);
    byte[] GenerateAnalyticsPdf(AnalyticsPdfModel model);
    byte[] GeneratePatientHistoryPdf(PatientHistoryPdfModel model);
}
