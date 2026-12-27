namespace MedLedger.Core.Entities;

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public string AuthorName { get; set; } = "Clinic";
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string DiffJson { get; set; } = "{}";
    public string CreatedAt { get; set; } = string.Empty;
}
