namespace MedLedger.Core.Entities;

public sealed class ConsultationAddendum
{
    public Guid Id { get; set; }
    public Guid ConsultationId { get; set; }
    public string AuthorName { get; set; } = "Clinic";
    public string NoteText { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;

    public Consultation? Consultation { get; set; }
}
