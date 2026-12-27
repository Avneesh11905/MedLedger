namespace MedLedger.Core.Entities;

public sealed class NotificationOutbox
{
    public Guid Id { get; set; }
    public Guid? AppointmentId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string Channel { get; set; } = "WHATSAPP";
    public string ProviderMode { get; set; } = "WA_ME_LINK";
    public string RecipientType { get; set; } = "PATIENT";
    public string? RecipientAddress { get; set; }
    public string TemplateCode { get; set; } = "APPT_BOOKED";
    public string PayloadJson { get; set; } = "{}";
    public string? AttachmentLocalPath { get; set; }
    public string Status { get; set; } = "PENDING";
    public int AttemptCount { get; set; }
    public string? ProviderMessageId { get; set; }
    public string? LastError { get; set; }
    public string? NextAttemptAt { get; set; }
    public string? SentAt { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public Appointment? Appointment { get; set; }
}
