namespace MedLedger.Core.Entities;

public sealed class ClinicSetting
{
    public string Key { get; set; } = string.Empty;
    public string ValueText { get; set; } = string.Empty;
    public bool IsEncrypted { get; set; }
    public string UpdatedAt { get; set; } = string.Empty;
}
