using System.Text.Json;
using MedLedger.Core.Entities;
using MedLedger.SharedKernel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Persistence;

public sealed class MedLedgerDbContext(DbContextOptions<MedLedgerDbContext> options) : DbContext(options)
{
    public DbSet<ClinicSetting> ClinicSettings => Set<ClinicSetting>();
    public DbSet<Counter> Counters => Set<Counter>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Consultation> Consultations => Set<Consultation>();
    public DbSet<ConsultationAddendum> ConsultationAddendums => Set<ConsultationAddendum>();
    public DbSet<PrescriptionItem> PrescriptionItems => Set<PrescriptionItem>();
    public DbSet<Treatment> Treatments => Set<Treatment>();
    public DbSet<ConsultationTreatment> ConsultationTreatments => Set<ConsultationTreatment>();
    public DbSet<ClinicalReport> ClinicalReports => Set<ClinicalReport>();
    public DbSet<Medicine> Medicines => Set<Medicine>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();
    public DbSet<NotificationOutbox> NotificationOutbox => Set<NotificationOutbox>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        const string unitsSql = "'TABLET', 'CAPSULE', 'BOTTLE', 'VIAL', 'AMPOULE', 'STRIP', 'SACHET', 'TUBE', 'ML', 'MG', 'DROP', 'BOX', 'UNIT'";

        b.Entity<ClinicSetting>(e =>
        {
            e.ToTable("clinic_settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasColumnName("key");
            e.Property(x => x.ValueText).HasColumnName("value_text").IsRequired();
            e.Property(x => x.IsEncrypted).HasColumnName("is_encrypted");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        });

        b.Entity<Counter>(e =>
        {
            e.ToTable("counters");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasColumnName("key");
            e.Property(x => x.NextValue).HasColumnName("next_value");
        });

        b.Entity<Patient>(e =>
        {
            e.ToTable("patients", t =>
            {
                t.HasCheckConstraint("chk_patient_sex", "sex IN ('FEMALE', 'MALE', 'OTHER')");
                t.HasCheckConstraint("chk_patient_channel", "preferred_channel IN ('WHATSAPP', 'NONE')");
                t.HasCheckConstraint("chk_patient_wa_consent", "preferred_channel != 'WHATSAPP' OR whatsapp_consent_at IS NOT NULL");
                t.HasCheckConstraint("chk_patient_email_opt_in", "email_opt_in = 0 OR (email IS NOT NULL AND length(trim(email)) > 0)");
                t.HasCheckConstraint("chk_patient_email_consent", "email_opt_in = 0 OR email_consent_at IS NOT NULL");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.PatientCode).HasColumnName("patient_code").IsRequired();
            e.HasIndex(x => x.PatientCode).IsUnique();
            e.Property(x => x.FullName).HasColumnName("full_name").IsRequired();
            e.HasIndex(x => x.FullName).HasDatabaseName("ix_patients_name");
            e.Property(x => x.DateOfBirth).HasColumnName("date_of_birth");
            e.Property(x => x.IsDobEstimated).HasColumnName("is_dob_estimated");
            e.Property(x => x.Sex).HasColumnName("sex").IsRequired();
            e.Property(x => x.BloodGroup).HasColumnName("blood_group");
            e.Property(x => x.PhoneE164).HasColumnName("phone_e164").IsRequired();
            e.HasIndex(x => x.PhoneE164).HasDatabaseName("ix_patients_phone");
            e.Property(x => x.AlternatePhone).HasColumnName("alternate_phone");
            e.Property(x => x.Email).HasColumnName("email");
            e.Property(x => x.Address).HasColumnName("address");
            e.Property(x => x.EmergencyContactName).HasColumnName("emergency_contact_name");
            e.Property(x => x.EmergencyContactPhone).HasColumnName("emergency_contact_phone");
            e.Property(x => x.Allergies).HasColumnName("allergies");
            e.Property(x => x.ChronicConditions).HasColumnName("chronic_conditions");
            e.Property(x => x.MedicalNotes).HasColumnName("medical_notes");
            e.Property(x => x.PreferredChannel).HasColumnName("preferred_channel").IsRequired();
            e.Property(x => x.EmailOptIn).HasColumnName("email_opt_in");
            e.Property(x => x.EmailConsentAt).HasColumnName("email_consent_at");
            e.Property(x => x.WhatsappConsentAt).HasColumnName("whatsapp_consent_at");
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        });

        b.Entity<Appointment>(e =>
        {
            e.ToTable("appointments", t =>
            {
                t.HasCheckConstraint("chk_appt_status", "status IN ('SCHEDULED', 'CONFIRMED', 'CHECKED_IN', 'CANCELLED', 'NO_SHOW')");
                t.HasCheckConstraint("chk_appt_visit_type", "visit_type IN ('FIRST_VISIT', 'FOLLOW_UP')");
                t.HasCheckConstraint("chk_appt_time_order", "scheduled_end_utc > scheduled_start_utc");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.PatientId).HasColumnName("patient_id");
            e.Property(x => x.ScheduledStartUtc).HasColumnName("scheduled_start_utc").IsRequired();
            e.Property(x => x.ScheduledEndUtc).HasColumnName("scheduled_end_utc").IsRequired();
            e.Property(x => x.Status).HasColumnName("status").IsRequired();
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.ChiefComplaint).HasColumnName("chief_complaint");
            e.Property(x => x.InternalNotes).HasColumnName("internal_notes");
            e.Property(x => x.IsWalkIn).HasColumnName("is_walk_in");
            e.Property(x => x.VisitType).HasColumnName("visit_type").HasDefaultValue("FIRST_VISIT").IsRequired();
            e.Property(x => x.FollowUpOfConsultationId).HasColumnName("follow_up_of_consultation_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            e.HasIndex(x => x.ScheduledStartUtc).HasDatabaseName("ix_appointments_date");
            e.HasIndex(x => x.PatientId).HasDatabaseName("ix_appointments_patient_id");
            e.HasIndex(x => x.FollowUpOfConsultationId).HasDatabaseName("ix_appointments_follow_up_of");
            e.HasOne(x => x.Patient).WithMany(p => p.Appointments).HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FollowUpOfConsultation).WithMany().HasForeignKey(x => x.FollowUpOfConsultationId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Consultation>(e =>
        {
            e.ToTable("consultations", t =>
            {
                t.HasCheckConstraint("chk_consult_status", "status IN ('DRAFT', 'FINALIZED')");
                t.HasCheckConstraint("chk_consult_visit_type", "visit_type IN ('FIRST_VISIT', 'FOLLOW_UP')");
                t.HasCheckConstraint("chk_consult_draft_unpaid", "status != 'DRAFT' OR (payment_status = 'UNPAID' AND paid_at IS NULL AND payment_mode IS NULL)");
                t.HasCheckConstraint("chk_consult_finalized", "status != 'FINALIZED' OR (finalized_at IS NOT NULL AND currency_code IS NOT NULL)");
                t.HasCheckConstraint("chk_consult_fee_nonneg", "consultation_fee IS NULL OR consultation_fee >= 0");
                t.HasCheckConstraint("chk_consult_med_nonneg", "medicine_charge IS NULL OR medicine_charge >= 0");
                t.HasCheckConstraint("chk_consult_discount", "discount_amount >= 0 AND discount_amount <= COALESCE(consultation_fee, 0) + COALESCE(medicine_charge, 0)");
                t.HasCheckConstraint("chk_consult_pay_status", "payment_status IN ('PAID', 'UNPAID', 'WAIVED')");
                t.HasCheckConstraint("chk_consult_pay_mode", "payment_mode IS NULL OR payment_mode IN ('CASH', 'UPI', 'CARD', 'OTHER')");
                t.HasCheckConstraint("chk_consult_waived", "payment_status != 'WAIVED' OR (paid_at IS NULL AND payment_mode IS NULL)");
                t.HasCheckConstraint("chk_consult_unpaid", "payment_status != 'UNPAID' OR (paid_at IS NULL AND payment_mode IS NULL)");
                t.HasCheckConstraint("chk_consult_paid", "payment_status != 'PAID' OR (paid_at IS NOT NULL AND (payment_mode IS NOT NULL OR COALESCE(consultation_fee, 0) + COALESCE(medicine_charge, 0) - discount_amount = 0))");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.AppointmentId).HasColumnName("appointment_id");
            e.HasIndex(x => x.AppointmentId).IsUnique();
            e.Property(x => x.PatientId).HasColumnName("patient_id");
            e.Property(x => x.Status).HasColumnName("status").IsRequired();
            e.Property(x => x.VisitType).HasColumnName("visit_type").HasDefaultValue("FIRST_VISIT").IsRequired();
            e.Property(x => x.FollowUpOfConsultationId).HasColumnName("follow_up_of_consultation_id");
            e.Property(x => x.VitalsJson).HasColumnName("vitals_json");
            e.Property(x => x.ChiefComplaint).HasColumnName("chief_complaint");
            e.Property(x => x.DiagnosisSummary).HasColumnName("diagnosis_summary");
            e.Property(x => x.ClinicalNotes).HasColumnName("clinical_notes");
            e.Property(x => x.TreatmentsJson).HasColumnName("treatments_json");
            e.Property(x => x.FollowUpDate).HasColumnName("follow_up_date");
            e.Property(x => x.CurrencyCode).HasColumnName("currency_code");
            e.Property(x => x.ConsultationFeeMinor).HasColumnName("consultation_fee");
            e.Property(x => x.MedicineChargeMinor).HasColumnName("medicine_charge");
            e.Property(x => x.DiscountAmountMinor).HasColumnName("discount_amount");
            e.Property(x => x.PaymentStatus).HasColumnName("payment_status").HasDefaultValue("UNPAID").IsRequired();
            e.Property(x => x.PaymentMode).HasColumnName("payment_mode");
            e.Property(x => x.PaidAt).HasColumnName("paid_at");
            e.Property(x => x.FinalizedAt).HasColumnName("finalized_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            e.HasIndex(x => new { x.PatientId, x.FinalizedAt }).HasDatabaseName("ix_consultations_patient_date");
            e.HasIndex(x => x.FinalizedAt).HasDatabaseName("ix_consultations_finalized_at");
            e.HasIndex(x => x.FollowUpOfConsultationId).HasDatabaseName("ix_consultations_follow_up_of");
            e.HasOne(x => x.Appointment).WithOne(a => a.Consultation).HasForeignKey<Consultation>(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Patient).WithMany(p => p.Consultations).HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FollowUpOfConsultation).WithMany().HasForeignKey(x => x.FollowUpOfConsultationId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ConsultationAddendum>(e =>
        {
            e.ToTable("consultation_addendums");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConsultationId).HasColumnName("consultation_id");
            e.Property(x => x.AuthorName).HasColumnName("author_name").IsRequired();
            e.Property(x => x.NoteText).HasColumnName("note_text").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.HasOne(x => x.Consultation).WithMany(c => c.Addendums).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PrescriptionItem>(e =>
        {
            e.ToTable("prescription_items", t =>
            {
                t.HasCheckConstraint("chk_rx_qty_presc", "quantity_prescribed > 0");
                t.HasCheckConstraint("chk_rx_qty_disp", "quantity_dispensed >= 0 AND quantity_dispensed <= quantity_prescribed");
                t.HasCheckConstraint("chk_rx_deducted_pos", "stock_deducted = 0 OR quantity_dispensed > 0");
                t.HasCheckConstraint("chk_rx_source", "dispensing_source IN ('IN_CLINIC', 'EXTERNAL_PHARMACY')");
                t.HasCheckConstraint("chk_rx_in_clinic_med", "dispensing_source != 'IN_CLINIC' OR medicine_id IS NOT NULL");
                t.HasCheckConstraint("chk_rx_external", "dispensing_source != 'EXTERNAL_PHARMACY' OR (stock_deducted = 0 AND quantity_dispensed = 0 AND unit_price_snapshot IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConsultationId).HasColumnName("consultation_id");
            e.Property(x => x.MedicineId).HasColumnName("medicine_id");
            e.Property(x => x.MedicineNameSnapshot).HasColumnName("medicine_name_snapshot").IsRequired();
            e.Property(x => x.UnitSnapshot).HasColumnName("unit_snapshot").IsRequired();
            e.Property(x => x.UnitPriceSnapshotMinor).HasColumnName("unit_price_snapshot");
            e.Property(x => x.DispensingSource).HasColumnName("dispensing_source").IsRequired();
            e.Property(x => x.Dosage).HasColumnName("dosage");
            e.Property(x => x.Frequency).HasColumnName("frequency");
            e.Property(x => x.Route).HasColumnName("route");
            e.Property(x => x.Duration).HasColumnName("duration");
            e.Property(x => x.Instructions).HasColumnName("instructions");
            e.Property(x => x.QuantityPrescribedMilli).HasColumnName("quantity_prescribed");
            e.Property(x => x.QuantityDispensedMilli).HasColumnName("quantity_dispensed");
            e.Property(x => x.StockDeducted).HasColumnName("stock_deducted");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.HasOne(x => x.Consultation).WithMany(c => c.PrescriptionItems).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Medicine).WithMany(m => m.PrescriptionItems).HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ClinicalReport>(e =>
        {
            e.ToTable("clinical_reports", t =>
                t.HasCheckConstraint("chk_report_paper", "paper_size IN ('A4', 'A5')"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ReportCode).HasColumnName("report_code").IsRequired();
            e.HasIndex(x => x.ReportCode).IsUnique();
            e.Property(x => x.ConsultationId).HasColumnName("consultation_id");
            e.Property(x => x.ReportSnapshotJson).HasColumnName("report_snapshot_json").IsRequired();
            e.Property(x => x.LocalFilePath).HasColumnName("local_file_path").IsRequired();
            e.Property(x => x.PaperSize).HasColumnName("paper_size").IsRequired();
            e.Property(x => x.Sha256Hash).HasColumnName("sha256_hash").IsRequired();
            e.Property(x => x.GeneratedAt).HasColumnName("generated_at").IsRequired();
            e.HasOne(x => x.Consultation).WithMany(c => c.Reports).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Medicine>(e =>
        {
            e.ToTable("medicines", t =>
            {
                t.HasCheckConstraint("chk_med_qty_nonneg", "current_quantity >= 0");
                t.HasCheckConstraint("chk_med_cost_nonneg", "unit_cost IS NULL OR unit_cost >= 0");
                t.HasCheckConstraint("chk_med_price_nonneg", "unit_price IS NULL OR unit_price >= 0");
                t.HasCheckConstraint("chk_med_base_unit", $"base_unit IN ({unitsSql})");
                t.HasCheckConstraint("chk_med_pack_unit", $"pack_unit IS NULL OR pack_unit IN ({unitsSql})");
                t.HasCheckConstraint("chk_med_pack_pair", "(pack_unit IS NULL AND pack_size IS NULL) OR (pack_unit IS NOT NULL AND pack_size IS NOT NULL AND pack_size > 0 AND pack_unit != base_unit)");
                t.HasCheckConstraint("chk_med_thresholds", "critical_threshold >= 0 AND low_threshold > critical_threshold");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Sku).HasColumnName("sku").IsRequired();
            e.HasIndex(x => x.Sku).IsUnique();
            e.Property(x => x.GenericName).HasColumnName("generic_name").IsRequired();
            e.HasIndex(x => x.GenericName).HasDatabaseName("ix_medicines_name");
            e.Property(x => x.BrandName).HasColumnName("brand_name");
            e.Property(x => x.Category).HasColumnName("category");
            e.Property(x => x.StrengthForm).HasColumnName("strength_form");
            e.Property(x => x.Manufacturer).HasColumnName("manufacturer");
            e.Property(x => x.UnitCostMinor).HasColumnName("unit_cost");
            e.Property(x => x.UnitPriceMinor).HasColumnName("unit_price");
            e.Property(x => x.BaseUnit).HasColumnName("base_unit").IsRequired();
            e.Property(x => x.PackUnit).HasColumnName("pack_unit");
            e.Property(x => x.PackSizeMilli).HasColumnName("pack_size");
            e.Property(x => x.CurrentQuantityMilli).HasColumnName("current_quantity");
            e.Property(x => x.LowThresholdMilli).HasColumnName("low_threshold");
            e.Property(x => x.CriticalThresholdMilli).HasColumnName("critical_threshold");
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        });

        b.Entity<StockTransaction>(e =>
        {
            e.ToTable("stock_transactions", t =>
            {
                t.HasCheckConstraint("chk_stx_balance_nonneg", "balance_after >= 0");
                t.HasCheckConstraint("chk_stx_type", "tx_type IN ('RESTOCK_IN', 'DISPENSED_OUT', 'MANUAL_ADJUSTMENT_IN', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF', 'RETURN_REVERSAL')");
                t.HasCheckConstraint("chk_stx_sign", "(tx_type IN ('RESTOCK_IN', 'MANUAL_ADJUSTMENT_IN', 'RETURN_REVERSAL') AND quantity_delta > 0) OR (tx_type IN ('DISPENSED_OUT', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF') AND quantity_delta < 0)");
                t.HasCheckConstraint("chk_stx_reason", "tx_type NOT IN ('MANUAL_ADJUSTMENT_IN', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF', 'RETURN_REVERSAL') OR (reason IS NOT NULL AND length(trim(reason)) > 0)");
                t.HasCheckConstraint("chk_stx_rx_refs", "tx_type NOT IN ('DISPENSED_OUT', 'RETURN_REVERSAL') OR (reference_prescription_item_id IS NOT NULL AND reference_consultation_id IS NOT NULL)");
                t.HasCheckConstraint("chk_stx_cost_nonneg", "total_cost IS NULL OR total_cost >= 0");
                t.HasCheckConstraint("chk_stx_payment_status", "payment_status IS NULL OR payment_status IN ('PAID', 'UNPAID')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.MedicineId).HasColumnName("medicine_id");
            e.Property(x => x.TxType).HasColumnName("tx_type").IsRequired();
            e.Property(x => x.QuantityDeltaMilli).HasColumnName("quantity_delta");
            e.Property(x => x.BalanceAfterMilli).HasColumnName("balance_after");
            e.Property(x => x.ReferenceConsultationId).HasColumnName("reference_consultation_id");
            e.Property(x => x.ReferencePrescriptionItemId).HasColumnName("reference_prescription_item_id");
            e.Property(x => x.BatchNumber).HasColumnName("batch_number");
            e.Property(x => x.ExpiryDate).HasColumnName("expiry_date");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.TotalCostMinor).HasColumnName("total_cost");
            e.Property(x => x.SupplierId).HasColumnName("supplier_id");
            e.Property(x => x.SupplierName).HasColumnName("supplier_name");
            e.Property(x => x.SupplierPhone).HasColumnName("supplier_phone");
            e.Property(x => x.PaymentStatus).HasColumnName("payment_status");
            e.Property(x => x.PaymentMode).HasColumnName("payment_mode");
            e.Property(x => x.PaidAt).HasColumnName("paid_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.HasIndex(x => new { x.MedicineId, x.CreatedAt }).HasDatabaseName("ix_stock_tx_medicine_date");
            e.HasIndex(x => x.SupplierId).HasDatabaseName("ix_stock_tx_supplier");
            e.HasIndex(x => x.ReferencePrescriptionItemId).IsUnique().HasDatabaseName("ux_stock_tx_single_dispense").HasFilter("tx_type = 'DISPENSED_OUT'");
            e.HasIndex(x => x.ReferencePrescriptionItemId).IsUnique().HasDatabaseName("ux_stock_tx_single_reversal").HasFilter("tx_type = 'RETURN_REVERSAL'");
            e.HasOne(x => x.Medicine).WithMany(m => m.StockTransactions).HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Supplier).WithMany(s => s.StockTransactions).HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Consultation).WithMany(c => c.StockTransactions).HasForeignKey(x => x.ReferenceConsultationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PrescriptionItem).WithMany(p => p.StockTransactions).HasForeignKey(x => x.ReferencePrescriptionItemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Supplier>(e =>
        {
            e.ToTable("suppliers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name").IsRequired();
            e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_suppliers_name");
            e.Property(x => x.Phone).HasColumnName("phone");
            e.Property(x => x.Address).HasColumnName("address");
            e.Property(x => x.GstNumber).HasColumnName("gst_number");
            e.Property(x => x.Notes).HasColumnName("notes");
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        });

        b.Entity<NotificationOutbox>(e =>
        {
            e.ToTable("notification_outbox", t =>
            {
                t.HasCheckConstraint("chk_outbox_channel", "channel IN ('WHATSAPP', 'EMAIL')");
                t.HasCheckConstraint("chk_outbox_provider", "provider_mode IN ('WA_ME_LINK', 'META_CLOUD_API', 'SMTP', 'MOCK_LOG', 'DISABLED')");
                t.HasCheckConstraint("chk_outbox_pair", "(channel = 'WHATSAPP' AND provider_mode IN ('WA_ME_LINK', 'META_CLOUD_API', 'MOCK_LOG', 'DISABLED')) OR (channel = 'EMAIL' AND provider_mode IN ('SMTP', 'MOCK_LOG', 'DISABLED'))");
                t.HasCheckConstraint("chk_outbox_recip_type", "recipient_type IN ('PATIENT', 'MANUAL_EXPORT')");
                t.HasCheckConstraint("chk_outbox_recip_addr", "status = 'DISABLED' OR (recipient_address IS NOT NULL AND length(trim(recipient_address)) > 0)");
                t.HasCheckConstraint("chk_outbox_attempts", "attempt_count >= 0");
                t.HasCheckConstraint("chk_outbox_template", "template_code IN ('APPT_BOOKED', 'APPT_RESCHEDULED', 'APPT_CONFIRMED', 'APPT_CANCELLED', 'APPT_REMINDER', 'REPORT_PDF', 'ANALYTICS_REPORT')");
                t.HasCheckConstraint("chk_outbox_status", "status IN ('PENDING', 'LINK_READY', 'SENT', 'SENT_MANUAL', 'MOCK_SENT', 'DISABLED', 'SUPERSEDED', 'FAILED', 'DEAD_LETTER')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.AppointmentId).HasColumnName("appointment_id");
            e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
            e.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("ux_outbox_idempotency_key");
            e.Property(x => x.Channel).HasColumnName("channel").IsRequired();
            e.Property(x => x.ProviderMode).HasColumnName("provider_mode").IsRequired();
            e.Property(x => x.RecipientType).HasColumnName("recipient_type").IsRequired();
            e.Property(x => x.RecipientAddress).HasColumnName("recipient_address");
            e.Property(x => x.TemplateCode).HasColumnName("template_code").IsRequired();
            e.Property(x => x.PayloadJson).HasColumnName("payload_json").IsRequired();
            e.Property(x => x.AttachmentLocalPath).HasColumnName("attachment_local_path");
            e.Property(x => x.Status).HasColumnName("status").IsRequired();
            e.Property(x => x.AttemptCount).HasColumnName("attempt_count");
            e.Property(x => x.ProviderMessageId).HasColumnName("provider_message_id");
            e.Property(x => x.LastError).HasColumnName("last_error");
            e.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
            e.Property(x => x.SentAt).HasColumnName("sent_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            e.HasIndex(x => x.NextAttemptAt).HasDatabaseName("ix_outbox_pending_poll").HasFilter("status IN ('PENDING', 'FAILED')");
            e.HasIndex(x => x.AppointmentId).HasDatabaseName("ix_outbox_appointment_id");
            e.HasOne(x => x.Appointment).WithMany(a => a.Notifications).HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Treatment>(e =>
        {
            e.ToTable("treatments", t =>
                t.HasCheckConstraint("chk_treatment_fee_nonneg", "fee >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name").IsRequired();
            e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_treatments_name");
            e.Property(x => x.FeeMinor).HasColumnName("fee");
            e.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        });

        b.Entity<ConsultationTreatment>(e =>
        {
            e.ToTable("consultation_treatments", t =>
                t.HasCheckConstraint("chk_ct_fee_nonneg", "fee_snapshot >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConsultationId).HasColumnName("consultation_id");
            e.Property(x => x.TreatmentId).HasColumnName("treatment_id");
            e.Property(x => x.NameSnapshot).HasColumnName("name_snapshot").IsRequired();
            e.Property(x => x.FeeSnapshotMinor).HasColumnName("fee_snapshot");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.HasIndex(x => x.ConsultationId).HasDatabaseName("ix_consultation_treatments_consultation");
            e.HasIndex(x => x.TreatmentId).HasDatabaseName("ix_consultation_treatments_treatment");
            e.HasOne(x => x.Consultation).WithMany(c => c.Treatments).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Treatment).WithMany(t => t.ConsultationTreatments).HasForeignKey(x => x.TreatmentId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs", t =>
                t.HasCheckConstraint("chk_audit_action",
                    "action IN ('CONSULTATION_FINALIZED', 'BILLING_ADJUSTED', 'STOCK_REVERSED', 'STOCK_ADJUSTED', 'THRESHOLD_UPDATED', 'MEDICINES_CSV_IMPORTED', 'SETTINGS_UPDATED', 'ADDENDUM_ADDED', 'PATIENT_ARCHIVED', 'PATIENT_RESTORED', 'MEDICINE_ARCHIVED', 'MEDICINE_RESTORED', 'BACKUP_CREATED', 'BACKUP_RESTORED')"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.AuthorName).HasColumnName("author_name").IsRequired();
            e.Property(x => x.Action).HasColumnName("action").IsRequired();
            e.Property(x => x.EntityType).HasColumnName("entity_type").IsRequired();
            e.Property(x => x.EntityId).HasColumnName("entity_id");
            e.Property(x => x.DiffJson).HasColumnName("diff_json").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.CreatedAt }).HasDatabaseName("ix_audit_logs_entity_date");
        });
    }

    private const string InitialMigrationId = "20261227180323_InitialCreate";
    private const string StockPurchasePaymentsMigrationId = "20261227214752_AddStockPurchasePayments";
    private const string SuppliersTableMigrationId = "20261227224044_AddSuppliersTable";
    private const string TreatmentsTablesMigrationId = "20261228004952_AddTreatmentsTables";
    private const string ConsultationVisitTypeMigrationId = "20270102020500_AddConsultationVisitType";
    private const string AppointmentVisitTypeMigrationId = "20270102021500_AddAppointmentVisitType";
    private const string EfProductVersion = "10.0.16";
    private const string CurrentDataRepairsVersion = "1";
    private const int MaxPreMigrationBackups = 5;

    public async Task MigrateWithBackupAsync(string dbPath, string backupDir, CancellationToken ct = default)
    {
        var dbExists = File.Exists(dbPath) && new FileInfo(dbPath).Length > 0;
        if (dbExists)
        {
            var hasPatientsTable = await TableExistsAsync("patients", ct);
            var hasHistoryTable = await TableExistsAsync("__EFMigrationsHistory", ct);
            var hasHistoryRows = hasHistoryTable && await HistoryHasRowsAsync(ct);

            // Legacy PCs created via EnsureCreatedAsync() have tables but no __EFMigrationsHistory.
            // Baseline them cleanly so MigrateAsync() does not fail with "table already exists".
            if (hasPatientsTable && !hasHistoryRows)
            {
                await BackupDatabaseFileAsync(dbPath, backupDir, "pre-baseline", ct);
                await EnsureTreatmentsColumnAsync(ct);
                await Database.ExecuteSqlRawAsync(
                    "CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL);",
                    ct);
                await Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({InitialMigrationId}, {EfProductVersion});",
                    ct);
                if (await ColumnExistsAsync("stock_transactions", "paid_at", ct))
                {
                    await Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({StockPurchasePaymentsMigrationId}, {EfProductVersion});",
                        ct);
                }
                if (await TableExistsAsync("suppliers", ct))
                {
                    await Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({SuppliersTableMigrationId}, {EfProductVersion});",
                        ct);
                }
                if (await TableExistsAsync("treatments", ct) && await TableExistsAsync("consultation_treatments", ct))
                {
                    await Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({TreatmentsTablesMigrationId}, {EfProductVersion});",
                        ct);
                }
                if (await ColumnExistsAsync("consultations", "visit_type", ct)
                    && await ColumnExistsAsync("consultations", "follow_up_of_consultation_id", ct))
                {
                    await Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({ConsultationVisitTypeMigrationId}, {EfProductVersion});",
                        ct);
                }
                if (await ColumnExistsAsync("appointments", "visit_type", ct)
                    && await ColumnExistsAsync("appointments", "follow_up_of_consultation_id", ct))
                {
                    await Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({AppointmentVisitTypeMigrationId}, {EfProductVersion});",
                        ct);
                }
            }
        }

        var pending = (await Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            if (dbExists)
                await BackupDatabaseFileAsync(dbPath, backupDir, "pre-migration", ct);

            await Database.MigrateAsync(ct);
        }

        await InitializeSqlitePragmasAsync(ct);

        var appliedRepairsVersion = await ClinicSettings.AsNoTracking()
            .Where(s => s.Key == SettingsKeys.StartupDataRepairsVersion)
            .Select(s => s.ValueText)
            .FirstOrDefaultAsync(ct);

        if (pending.Count > 0 || !string.Equals(appliedRepairsVersion, CurrentDataRepairsVersion, StringComparison.Ordinal))
        {
            await RepairLocalizedUtcTimestampsAsync(ct);
            await BackfillSuppliersFromTransactionsAsync(ct);
            await BackfillTreatmentsFromJsonAsync(ct);

            var marker = await ClinicSettings.FirstOrDefaultAsync(s => s.Key == SettingsKeys.StartupDataRepairsVersion, ct);
            var now = UtcTime.NowUtc();
            if (marker is null)
            {
                ClinicSettings.Add(new ClinicSetting
                {
                    Key = SettingsKeys.StartupDataRepairsVersion,
                    ValueText = CurrentDataRepairsVersion,
                    IsEncrypted = false,
                    UpdatedAt = now
                });
            }
            else
            {
                marker.ValueText = CurrentDataRepairsVersion;
                marker.UpdatedAt = now;
            }
            await SaveChangesAsync(ct);
        }
    }

    private sealed record LegacyTreatmentJson(string Name, decimal Fee);

    private async Task BackfillTreatmentsFromJsonAsync(CancellationToken ct)
    {
        var now = UtcTime.NowUtc();
        var existingTreatments = await Treatments.ToListAsync(ct);
        var byName = existingTreatments.ToDictionary(t => t.Name.Trim().ToLowerInvariant(), t => t);
        var changed = false;

        // 1) Backfill catalog treatments from legacy clinic_settings.treatments_catalog_json
        if (existingTreatments.Count == 0)
        {
            var rawCatalog = await ClinicSettings.AsNoTracking()
                .Where(s => s.Key == SettingsKeys.TreatmentsCatalogJson)
                .Select(s => s.ValueText)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(rawCatalog))
            {
                try
                {
                    var items = JsonSerializer.Deserialize<List<LegacyTreatmentJson>>(rawCatalog);
                    if (items is { Count: > 0 })
                    {
                        foreach (var item in items)
                        {
                            var name = item.Name?.Trim() ?? "";
                            if (name.Length == 0) continue;
                            var key = name.ToLowerInvariant();
                            if (byName.ContainsKey(key)) continue;
                            var t = new Treatment
                            {
                                Id = Guid.NewGuid(),
                                Name = name,
                                FeeMinor = ScaledMath.ToMinorUnits(Math.Max(0m, Math.Round(item.Fee, 2))),
                                IsActive = true,
                                CreatedAt = now,
                                UpdatedAt = now
                            };
                            Treatments.Add(t);
                            byName[key] = t;
                            changed = true;
                        }
                    }
                }
                catch (JsonException) { }
            }
        }

        // 2) Backfill consultation_treatments from legacy consultations.treatments_json
        var legacyConsults = await Consultations
            .Include(c => c.Treatments)
            .Where(c => c.TreatmentsJson != null && c.TreatmentsJson != "")
            .ToListAsync(ct);

        foreach (var c in legacyConsults)
        {
            if (c.Treatments.Count > 0) continue;
            try
            {
                var items = JsonSerializer.Deserialize<List<LegacyTreatmentJson>>(c.TreatmentsJson!);
                if (items is not { Count: > 0 }) continue;
                foreach (var item in items)
                {
                    var name = item.Name?.Trim() ?? "";
                    if (name.Length == 0) continue;
                    byName.TryGetValue(name.ToLowerInvariant(), out var catalogMatch);
                    ConsultationTreatments.Add(new ConsultationTreatment
                    {
                        Id = Guid.NewGuid(),
                        ConsultationId = c.Id,
                        TreatmentId = catalogMatch?.Id,
                        NameSnapshot = name,
                        FeeSnapshotMinor = ScaledMath.ToMinorUnits(Math.Max(0m, Math.Round(item.Fee, 2))),
                        CreatedAt = c.CreatedAt
                    });
                    changed = true;
                }
            }
            catch (JsonException) { }
        }

        if (changed)
            await SaveChangesAsync(ct);
    }

    private async Task BackfillSuppliersFromTransactionsAsync(CancellationToken ct)
    {
        var orphans = await StockTransactions
            .Where(t => t.TxType == "RESTOCK_IN" && t.SupplierId == null && t.SupplierName != null && t.SupplierName != "")
            .ToListAsync(ct);
        if (orphans.Count == 0) return;

        var existing = await Suppliers.ToListAsync(ct);
        var byName = existing.ToDictionary(s => s.Name.Trim().ToLowerInvariant(), s => s);
        var now = UtcTime.NowUtc();

        foreach (var tx in orphans)
        {
            var name = tx.SupplierName!.Trim();
            if (name.Length == 0) continue;
            var key = name.ToLowerInvariant();
            if (!byName.TryGetValue(key, out var sup))
            {
                sup = new Supplier
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    Phone = string.IsNullOrWhiteSpace(tx.SupplierPhone) ? null : tx.SupplierPhone.Trim(),
                    IsActive = true,
                    CreatedAt = tx.CreatedAt,
                    UpdatedAt = now
                };
                Suppliers.Add(sup);
                byName[key] = sup;
            }
            else if (string.IsNullOrWhiteSpace(sup.Phone) && !string.IsNullOrWhiteSpace(tx.SupplierPhone))
            {
                sup.Phone = tx.SupplierPhone.Trim();
            }
            tx.SupplierId = sup.Id;
        }

        await SaveChangesAsync(ct);
    }

    public async Task InitializeSqlitePragmasAsync(CancellationToken ct = default)
    {
        await Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL;", ct);
        await Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;", ct);
        await Database.ExecuteSqlRawAsync("PRAGMA busy_timeout = 5000;", ct);
        await EnsureTreatmentsColumnAsync(ct);
    }

    private async Task<T> WithConnectionAsync<T>(Func<System.Data.Common.DbConnection, Task<T>> action, CancellationToken ct)
    {
        var conn = Database.GetDbConnection();
        var openedHere = conn.State != System.Data.ConnectionState.Open;
        if (openedHere)
            await conn.OpenAsync(ct);
        try
        {
            return await action(conn);
        }
        finally
        {
            if (openedHere)
                await conn.CloseAsync();
        }
    }

    private Task<bool> TableExistsAsync(string tableName, CancellationToken ct)
        => WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            var param = cmd.CreateParameter();
            param.ParameterName = "$name";
            param.Value = tableName;
            cmd.Parameters.Add(param);
            return await cmd.ExecuteScalarAsync(ct) is not null;
        }, ct);

    private Task<bool> HistoryHasRowsAsync(CancellationToken ct)
        => WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM \"__EFMigrationsHistory\" LIMIT 1;";
            return await cmd.ExecuteScalarAsync(ct) is not null;
        }, ct);

    private Task<bool> ColumnExistsAsync(string tableName, string columnName, CancellationToken ct)
        => WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{tableName}\");";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }, ct);

    public static async Task CopyOnlineBackupAsync(string sourceDbPath, string destDbPath, CancellationToken ct = default)
    {
        await using var src = new SqliteConnection($"Data Source={sourceDbPath};Pooling=False");
        await using var dst = new SqliteConnection($"Data Source={destDbPath};Pooling=False");
        await src.OpenAsync(ct);
        await dst.OpenAsync(ct);
        src.BackupDatabase(dst);
        SqliteConnection.ClearPool(dst);
        SqliteConnection.ClearPool(src);
    }

    private static async Task BackupDatabaseFileAsync(string dbPath, string backupDir, string prefix, CancellationToken ct)
    {
        if (!File.Exists(dbPath) || new FileInfo(dbPath).Length == 0)
            return;

        Directory.CreateDirectory(backupDir);
        var backupPath = Path.Combine(backupDir, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.db");
        await CopyOnlineBackupAsync(dbPath, backupPath, ct);

        // Keep only the most recent pre-migration backups so disk usage stays bounded.
        var oldBackups = Directory.GetFiles(backupDir, $"{prefix}-*.db")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Skip(MaxPreMigrationBackups);
        foreach (var file in oldBackups)
        {
            try { File.Delete(file); } catch { }
        }
    }

    private async Task EnsureTreatmentsColumnAsync(CancellationToken ct)
    {
        if (!await ColumnExistsAsync("consultations", "treatments_json", ct))
            await Database.ExecuteSqlRawAsync("ALTER TABLE consultations ADD COLUMN treatments_json TEXT;", ct);
    }

    private async Task RepairLocalizedUtcTimestampsAsync(CancellationToken ct)
    {
        // Older builds formatted ISO UTC strings with CurrentCulture, so locales with "." as
        // time separator wrote values like "2026-12-28T12.04.16Z". Normalize them back to ":".
        // Update appointment start/end atomically so CHECK (scheduled_end_utc > scheduled_start_utc)
        // never fails mid-repair (ASCII ':' > '.').
        await Database.ExecuteSqlRawAsync(
            """
            UPDATE "appointments"
            SET "scheduled_start_utc" = CASE WHEN "scheduled_start_utc" LIKE '____-__-__T__.__.__Z' THEN substr("scheduled_start_utc", 1, 13) || ':' || substr("scheduled_start_utc", 15, 2) || ':' || substr("scheduled_start_utc", 18) ELSE "scheduled_start_utc" END,
                "scheduled_end_utc"   = CASE WHEN "scheduled_end_utc"   LIKE '____-__-__T__.__.__Z' THEN substr("scheduled_end_utc", 1, 13)   || ':' || substr("scheduled_end_utc", 15, 2)   || ':' || substr("scheduled_end_utc", 18)   ELSE "scheduled_end_utc" END
            WHERE "scheduled_start_utc" LIKE '____-__-__T__.__.__Z' OR "scheduled_end_utc" LIKE '____-__-__T__.__.__Z';
            """, ct);

        (string Table, string Column)[] columns =
        [
            ("clinic_settings", "updated_at"),
            ("patients", "email_consent_at"),
            ("patients", "whatsapp_consent_at"),
            ("patients", "created_at"),
            ("patients", "updated_at"),
            ("appointments", "created_at"),
            ("appointments", "updated_at"),
            ("consultations", "paid_at"),
            ("consultations", "finalized_at"),
            ("consultations", "created_at"),
            ("consultations", "updated_at"),
            ("consultation_addendums", "created_at"),
            ("prescription_items", "created_at"),
            ("clinical_reports", "generated_at"),
            ("medicines", "created_at"),
            ("medicines", "updated_at"),
            ("stock_transactions", "paid_at"),
            ("stock_transactions", "created_at"),
            ("suppliers", "created_at"),
            ("suppliers", "updated_at"),
            ("notification_outbox", "next_attempt_at"),
            ("notification_outbox", "sent_at"),
            ("notification_outbox", "created_at"),
            ("notification_outbox", "updated_at"),
            ("treatments", "created_at"),
            ("treatments", "updated_at"),
            ("consultation_treatments", "created_at"),
            ("audit_logs", "created_at")
        ];

        foreach (var (table, col) in columns)
        {
            var sql = $"UPDATE \"{table}\" SET \"{col}\" = substr(\"{col}\", 1, 13) || ':' || substr(\"{col}\", 15, 2) || ':' || substr(\"{col}\", 18) WHERE \"{col}\" LIKE '____-__-__T__.__.__Z';";
            await Database.ExecuteSqlRawAsync(sql, ct);
        }
    }

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginImmediateAsync(CancellationToken ct = default)
        => Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
}
