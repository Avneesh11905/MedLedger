namespace MedLedger.SharedKernel;

public static class DomainConstants
{
    public const string DefaultCurrency = "INR";
    public const int DefaultAppointmentDurationMinutes = 15;
    public const int MaxOutboxRetries = 5; // initial try + 5 retries = 6 total attempts
    public const string DefaultAuthorFallback = "Clinic";

    public static readonly string[] ValidSexValues = ["FEMALE", "MALE", "OTHER"];
    public static readonly string[] ValidPreferredChannels = ["WHATSAPP", "NONE"];
    public static readonly string[] ValidAppointmentStatuses = ["SCHEDULED", "CONFIRMED", "CHECKED_IN", "CANCELLED", "NO_SHOW"];
    public static readonly string[] SlotBlockingStatuses = ["SCHEDULED", "CONFIRMED", "CHECKED_IN"];
    public static readonly string[] ValidPaymentStatuses = ["PAID", "UNPAID", "WAIVED"];
    public static readonly string[] ValidPaymentModes = ["CASH", "UPI", "CARD", "OTHER"];
    public static readonly string[] ValidPaperSizes = ["A4", "A5"];
    public static readonly string[] ValidVisitTypes = ["FIRST_VISIT", "FOLLOW_UP"];

    public static readonly string[] ValidUnits =
    [
        "TABLET", "CAPSULE", "BOTTLE", "VIAL", "AMPOULE", "STRIP",
        "SACHET", "TUBE", "ML", "MG", "DROP", "BOX", "UNIT"
    ];

    public static readonly HashSet<string> ContinuousUnits = new(StringComparer.OrdinalIgnoreCase) { "ML", "MG" };
}

public static class StockStatus
{
    public const string InStock = "IN_STOCK";
    public const string LowStock = "LOW_STOCK";
    public const string Critical = "CRITICAL";
    public const string OutOfStock = "OUT_OF_STOCK";

    public static string Compute(long currentQtyMilli, long lowThresholdMilli, long criticalThresholdMilli)
    {
        if (currentQtyMilli <= 0) return OutOfStock;
        if (currentQtyMilli <= criticalThresholdMilli) return Critical;
        if (currentQtyMilli <= lowThresholdMilli) return LowStock;
        return InStock;
    }

    public static string ToDisplayLabel(string status) => status switch
    {
        InStock => "IN STOCK",
        LowStock => "LOW STOCK",
        Critical => "CRITICAL",
        OutOfStock => "OUT OF STOCK",
        _ => status
    };
}

public static class SettingsKeys
{
    public const string ClinicName = "clinic_name";
    public const string ClinicAddress = "clinic_address";
    public const string ClinicPhone = "clinic_phone";
    public const string ClinicLogoPath = "clinic_logo_path";
    public const string ClinicLogoBadge = "clinic_logo_badge";
    public const string ClinicRegNo = "clinic_reg_no";
    public const string DoctorName = "doctor_name";
    public const string DoctorQualification = "doctor_qualification";
    public const string DoctorRegNo = "doctor_reg_no";
    public const string DoctorPhone = "doctor_phone";
    public const string CurrencyCode = "currency_code";
    public const string DefaultAppointmentDuration = "default_appointment_duration";
    public const string DefaultConsultationFee = "default_consultation_fee";
    public const string FollowUpConsultationFee = "followup_consultation_fee";
    public const string FollowUpWindowDays = "followup_window_days";
    public const string TreatmentsCatalogJson = "treatments_catalog_json";
    public const string LastBackupAt = "last_backup_at";
    public const string AutoBackupFolder = "auto_backup_folder";

    public const string EmailProviderMode = "email_provider_mode";
    public const string SmtpHost = "smtp_host";
    public const string SmtpPort = "smtp_port";
    public const string SmtpSecure = "smtp_secure";
    public const string SmtpUsername = "smtp_username";
    public const string SmtpPassword = "smtp_password";
    public const string SmtpFromName = "smtp_from_name";
    public const string SmtpFromAddress = "smtp_from_address";
    public const string SmtpReplyTo = "smtp_reply_to";

    public const string WaProviderMode = "wa_provider_mode";
    public const string WaPhoneNumberId = "wa_phone_number_id";
    public const string WaAccessToken = "wa_access_token";
    public const string WaApiVersion = "wa_api_version";
    public const string WaTemplateBooked = "wa_template_booked";
    public const string WaTemplateConfirmed = "wa_template_confirmed";
    public const string WaTemplateRescheduled = "wa_template_rescheduled";
    public const string WaTemplateCancelled = "wa_template_cancelled";
    public const string WaTemplateReminder = "wa_template_reminder";
    public const string WaTemplateReportPdf = "wa_template_report_pdf";

    public const string UpdateGitHubToken = "update_github_token";
    public const string OnboardingCompleted = "onboarding_completed";
    public const string HiddenExternalMedicines = "hidden_external_medicines";
    public const string PrescriptionTemplatesJson = "prescription_templates_json";
    public const string StartupDataRepairsVersion = "startup_data_repairs_version";

    public static readonly HashSet<string> EncryptedKeys = new(StringComparer.Ordinal)
    {
        SmtpPassword,
        WaAccessToken,
        UpdateGitHubToken
    };
}
