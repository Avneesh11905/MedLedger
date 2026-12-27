namespace MedLedger.Core.Entities;

public sealed class Medicine
{
    public Guid Id { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string GenericName { get; set; } = string.Empty;
    public string? BrandName { get; set; }
    public string? Category { get; set; }
    public string? StrengthForm { get; set; }
    public string? Manufacturer { get; set; }
    public long? UnitCostMinor { get; set; }
    public long? UnitPriceMinor { get; set; }
    public string BaseUnit { get; set; } = "TABLET";
    public string? PackUnit { get; set; }
    public long? PackSizeMilli { get; set; }
    public long CurrentQuantityMilli { get; set; }
    public long LowThresholdMilli { get; set; }
    public long CriticalThresholdMilli { get; set; }
    public bool IsActive { get; set; } = true;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public ICollection<StockTransaction> StockTransactions { get; set; } = new List<StockTransaction>();
    public ICollection<PrescriptionItem> PrescriptionItems { get; set; } = new List<PrescriptionItem>();
}
