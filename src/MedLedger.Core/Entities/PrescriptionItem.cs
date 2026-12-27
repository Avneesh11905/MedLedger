namespace MedLedger.Core.Entities;

public sealed class PrescriptionItem
{
    public Guid Id { get; set; }
    public Guid ConsultationId { get; set; }
    public Guid? MedicineId { get; set; }
    public string MedicineNameSnapshot { get; set; } = string.Empty;
    public string UnitSnapshot { get; set; } = "UNIT";
    public long? UnitPriceSnapshotMinor { get; set; }
    public string DispensingSource { get; set; } = "EXTERNAL_PHARMACY";
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Route { get; set; }
    public string? Duration { get; set; }
    public string? Instructions { get; set; }
    public long QuantityPrescribedMilli { get; set; }
    public long QuantityDispensedMilli { get; set; }
    public bool StockDeducted { get; set; }
    public string CreatedAt { get; set; } = string.Empty;

    public Consultation? Consultation { get; set; }
    public Medicine? Medicine { get; set; }
    public ICollection<StockTransaction> StockTransactions { get; set; } = new List<StockTransaction>();
}
