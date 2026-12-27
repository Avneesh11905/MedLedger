namespace MedLedger.Core.Entities;

public sealed class Counter
{
    public string Key { get; set; } = string.Empty;
    public int NextValue { get; set; } = 1;
}
