namespace MedLedger.Core.Entities;

public sealed class Patient
{
    public Guid Id { get; set; }
    public string PatientCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? DateOfBirth { get; set; }
    public bool IsDobEstimated { get; set; }
    public string Sex { get; set; } = "OTHER";
    public string? BloodGroup { get; set; }
    public string PhoneE164 { get; set; } = string.Empty;
    public string? AlternatePhone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    public string? Allergies { get; set; }
    public string? ChronicConditions { get; set; }
    public string? MedicalNotes { get; set; }
    public string PreferredChannel { get; set; } = "NONE";
    public bool EmailOptIn { get; set; }
    public string? EmailConsentAt { get; set; }
    public string? WhatsappConsentAt { get; set; }
    public bool IsActive { get; set; } = true;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    public ICollection<Appointment> Appointments { get; set; } = new List<Appointment>();
    public ICollection<Consultation> Consultations { get; set; } = new List<Consultation>();
}
