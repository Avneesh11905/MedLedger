namespace MedLedger.Core.Entities;

public sealed class Treatment
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long FeeMinor { get; set; }
    public bool IsActive { get; set; } = true;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public ICollection<ConsultationTreatment> ConsultationTreatments { get; set; } = new List<ConsultationTreatment>();
}

public sealed class ConsultationTreatment
{
    public Guid Id { get; set; }
    public Guid ConsultationId { get; set; }
    public Guid? TreatmentId { get; set; }
    public string NameSnapshot { get; set; } = string.Empty;
    public long FeeSnapshotMinor { get; set; }
    public string CreatedAt { get; set; } = string.Empty;

    public Consultation? Consultation { get; set; }
    public Treatment? Treatment { get; set; }
}
