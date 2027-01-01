namespace MedLedger.Core.Entities;

public sealed class Appointment
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }
    public string ScheduledStartUtc { get; set; } = string.Empty;
    public string ScheduledEndUtc { get; set; } = string.Empty;
    public string Status { get; set; } = "SCHEDULED";
    public int Version { get; set; } = 1;
    public string? ChiefComplaint { get; set; }
    public string? InternalNotes { get; set; }
    public bool IsWalkIn { get; set; }
    public string VisitType { get; set; } = "FIRST_VISIT";
    public Guid? FollowUpOfConsultationId { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public Patient? Patient { get; set; }
    public Consultation? Consultation { get; set; }
    public Consultation? FollowUpOfConsultation { get; set; }
    public ICollection<NotificationOutbox> Notifications { get; set; } = new List<NotificationOutbox>();
}
