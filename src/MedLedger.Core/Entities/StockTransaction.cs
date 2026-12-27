namespace MedLedger.Core.Entities;

public sealed class StockTransaction
{
    public Guid Id { get; set; }
    public Guid MedicineId { get; set; }
    public string TxType { get; set; } = "RESTOCK_IN";
    public long QuantityDeltaMilli { get; set; }
    public long BalanceAfterMilli { get; set; }
    public Guid? ReferenceConsultationId { get; set; }
    public Guid? ReferencePrescriptionItemId { get; set; }
    public string? BatchNumber { get; set; }
    public string? ExpiryDate { get; set; }
    public string? Reason { get; set; }
    public string CreatedAt { get; set; } = string.Empty;

    public Medicine? Medicine { get; set; }
    public Consultation? Consultation { get; set; }
    public PrescriptionItem? PrescriptionItem { get; set; }
}
