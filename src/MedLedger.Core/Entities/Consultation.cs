namespace MedLedger.Core.Entities;

public sealed class Consultation
{
    public Guid Id { get; set; }
    public Guid AppointmentId { get; set; }
    public Guid PatientId { get; set; }
    public string Status { get; set; } = "DRAFT";
    public string VisitType { get; set; } = "FIRST_VISIT";
    public Guid? FollowUpOfConsultationId { get; set; }
    public string? VitalsJson { get; set; }
    public string? ChiefComplaint { get; set; }
    public string? DiagnosisSummary { get; set; }
    public string? ClinicalNotes { get; set; }
    public string? TreatmentsJson { get; set; }
    public string? FollowUpDate { get; set; }
    public string? CurrencyCode { get; set; }
    public long? ConsultationFeeMinor { get; set; }
    public long? MedicineChargeMinor { get; set; }
    public long DiscountAmountMinor { get; set; }
    public string PaymentStatus { get; set; } = "UNPAID";
    public string? PaymentMode { get; set; }
    public string? PaidAt { get; set; }
    public string? FinalizedAt { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public Appointment? Appointment { get; set; }
    public Patient? Patient { get; set; }
    public Consultation? FollowUpOfConsultation { get; set; }
    public ICollection<ConsultationAddendum> Addendums { get; set; } = new List<ConsultationAddendum>();
    public ICollection<PrescriptionItem> PrescriptionItems { get; set; } = new List<PrescriptionItem>();
    public ICollection<ConsultationTreatment> Treatments { get; set; } = new List<ConsultationTreatment>();
    public ICollection<ClinicalReport> Reports { get; set; } = new List<ClinicalReport>();
    public ICollection<StockTransaction> StockTransactions { get; set; } = new List<StockTransaction>();
}
