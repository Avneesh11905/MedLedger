namespace MedLedger.Core.Entities;

public sealed class ClinicalReport
{
    public Guid Id { get; set; }
    public string ReportCode { get; set; } = string.Empty;
    public Guid ConsultationId { get; set; }
    public string ReportSnapshotJson { get; set; } = "{}";
    public string LocalFilePath { get; set; } = string.Empty;
    public string PaperSize { get; set; } = "A4";
    public string Sha256Hash { get; set; } = string.Empty;
    public string GeneratedAt { get; set; } = string.Empty;

    public Consultation? Consultation { get; set; }
}
