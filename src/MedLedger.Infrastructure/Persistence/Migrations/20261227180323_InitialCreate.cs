using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MedLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    author_name = table.Column<string>(type: "TEXT", nullable: false),
                    action = table.Column<string>(type: "TEXT", nullable: false),
                    entity_type = table.Column<string>(type: "TEXT", nullable: false),
                    entity_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    diff_json = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => x.id);
                    table.CheckConstraint("chk_audit_action", "action IN ('CONSULTATION_FINALIZED', 'BILLING_ADJUSTED', 'STOCK_REVERSED', 'STOCK_ADJUSTED', 'THRESHOLD_UPDATED', 'MEDICINES_CSV_IMPORTED', 'SETTINGS_UPDATED', 'ADDENDUM_ADDED', 'PATIENT_ARCHIVED', 'PATIENT_RESTORED', 'MEDICINE_ARCHIVED', 'MEDICINE_RESTORED', 'BACKUP_CREATED', 'BACKUP_RESTORED')");
                });

            migrationBuilder.CreateTable(
                name: "clinic_settings",
                columns: table => new
                {
                    key = table.Column<string>(type: "TEXT", nullable: false),
                    value_text = table.Column<string>(type: "TEXT", nullable: false),
                    is_encrypted = table.Column<bool>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinic_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "counters",
                columns: table => new
                {
                    key = table.Column<string>(type: "TEXT", nullable: false),
                    next_value = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_counters", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "medicines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sku = table.Column<string>(type: "TEXT", nullable: false),
                    generic_name = table.Column<string>(type: "TEXT", nullable: false),
                    brand_name = table.Column<string>(type: "TEXT", nullable: true),
                    category = table.Column<string>(type: "TEXT", nullable: true),
                    strength_form = table.Column<string>(type: "TEXT", nullable: true),
                    manufacturer = table.Column<string>(type: "TEXT", nullable: true),
                    unit_cost = table.Column<long>(type: "INTEGER", nullable: true),
                    unit_price = table.Column<long>(type: "INTEGER", nullable: true),
                    base_unit = table.Column<string>(type: "TEXT", nullable: false),
                    pack_unit = table.Column<string>(type: "TEXT", nullable: true),
                    pack_size = table.Column<long>(type: "INTEGER", nullable: true),
                    current_quantity = table.Column<long>(type: "INTEGER", nullable: false),
                    low_threshold = table.Column<long>(type: "INTEGER", nullable: false),
                    critical_threshold = table.Column<long>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_medicines", x => x.id);
                    table.CheckConstraint("chk_med_base_unit", "base_unit IN ('TABLET', 'CAPSULE', 'BOTTLE', 'VIAL', 'AMPOULE', 'STRIP', 'SACHET', 'TUBE', 'ML', 'MG', 'DROP', 'BOX', 'UNIT')");
                    table.CheckConstraint("chk_med_cost_nonneg", "unit_cost IS NULL OR unit_cost >= 0");
                    table.CheckConstraint("chk_med_pack_pair", "(pack_unit IS NULL AND pack_size IS NULL) OR (pack_unit IS NOT NULL AND pack_size IS NOT NULL AND pack_size > 0 AND pack_unit != base_unit)");
                    table.CheckConstraint("chk_med_pack_unit", "pack_unit IS NULL OR pack_unit IN ('TABLET', 'CAPSULE', 'BOTTLE', 'VIAL', 'AMPOULE', 'STRIP', 'SACHET', 'TUBE', 'ML', 'MG', 'DROP', 'BOX', 'UNIT')");
                    table.CheckConstraint("chk_med_price_nonneg", "unit_price IS NULL OR unit_price >= 0");
                    table.CheckConstraint("chk_med_qty_nonneg", "current_quantity >= 0");
                    table.CheckConstraint("chk_med_thresholds", "critical_threshold >= 0 AND low_threshold > critical_threshold");
                });

            migrationBuilder.CreateTable(
                name: "patients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    patient_code = table.Column<string>(type: "TEXT", nullable: false),
                    full_name = table.Column<string>(type: "TEXT", nullable: false),
                    date_of_birth = table.Column<string>(type: "TEXT", nullable: true),
                    is_dob_estimated = table.Column<bool>(type: "INTEGER", nullable: false),
                    sex = table.Column<string>(type: "TEXT", nullable: false),
                    blood_group = table.Column<string>(type: "TEXT", nullable: true),
                    phone_e164 = table.Column<string>(type: "TEXT", nullable: false),
                    alternate_phone = table.Column<string>(type: "TEXT", nullable: true),
                    email = table.Column<string>(type: "TEXT", nullable: true),
                    address = table.Column<string>(type: "TEXT", nullable: true),
                    emergency_contact_name = table.Column<string>(type: "TEXT", nullable: true),
                    emergency_contact_phone = table.Column<string>(type: "TEXT", nullable: true),
                    allergies = table.Column<string>(type: "TEXT", nullable: true),
                    chronic_conditions = table.Column<string>(type: "TEXT", nullable: true),
                    medical_notes = table.Column<string>(type: "TEXT", nullable: true),
                    preferred_channel = table.Column<string>(type: "TEXT", nullable: false),
                    email_opt_in = table.Column<bool>(type: "INTEGER", nullable: false),
                    email_consent_at = table.Column<string>(type: "TEXT", nullable: true),
                    whatsapp_consent_at = table.Column<string>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patients", x => x.id);
                    table.CheckConstraint("chk_patient_channel", "preferred_channel IN ('WHATSAPP', 'NONE')");
                    table.CheckConstraint("chk_patient_email_consent", "email_opt_in = 0 OR email_consent_at IS NOT NULL");
                    table.CheckConstraint("chk_patient_email_opt_in", "email_opt_in = 0 OR (email IS NOT NULL AND length(trim(email)) > 0)");
                    table.CheckConstraint("chk_patient_sex", "sex IN ('FEMALE', 'MALE', 'OTHER')");
                    table.CheckConstraint("chk_patient_wa_consent", "preferred_channel != 'WHATSAPP' OR whatsapp_consent_at IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "appointments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    patient_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    scheduled_start_utc = table.Column<string>(type: "TEXT", nullable: false),
                    scheduled_end_utc = table.Column<string>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    version = table.Column<int>(type: "INTEGER", nullable: false),
                    chief_complaint = table.Column<string>(type: "TEXT", nullable: true),
                    internal_notes = table.Column<string>(type: "TEXT", nullable: true),
                    is_walk_in = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointments", x => x.id);
                    table.CheckConstraint("chk_appt_status", "status IN ('SCHEDULED', 'CONFIRMED', 'CHECKED_IN', 'CANCELLED', 'NO_SHOW')");
                    table.CheckConstraint("chk_appt_time_order", "scheduled_end_utc > scheduled_start_utc");
                    table.ForeignKey(
                        name: "FK_appointments_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "consultations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    appointment_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    patient_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    vitals_json = table.Column<string>(type: "TEXT", nullable: true),
                    chief_complaint = table.Column<string>(type: "TEXT", nullable: true),
                    diagnosis_summary = table.Column<string>(type: "TEXT", nullable: true),
                    clinical_notes = table.Column<string>(type: "TEXT", nullable: true),
                    treatments_json = table.Column<string>(type: "TEXT", nullable: true),
                    follow_up_date = table.Column<string>(type: "TEXT", nullable: true),
                    currency_code = table.Column<string>(type: "TEXT", nullable: true),
                    consultation_fee = table.Column<long>(type: "INTEGER", nullable: true),
                    medicine_charge = table.Column<long>(type: "INTEGER", nullable: true),
                    discount_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    payment_status = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "UNPAID"),
                    payment_mode = table.Column<string>(type: "TEXT", nullable: true),
                    paid_at = table.Column<string>(type: "TEXT", nullable: true),
                    finalized_at = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consultations", x => x.id);
                    table.CheckConstraint("chk_consult_discount", "discount_amount >= 0 AND discount_amount <= COALESCE(consultation_fee, 0) + COALESCE(medicine_charge, 0)");
                    table.CheckConstraint("chk_consult_draft_unpaid", "status != 'DRAFT' OR (payment_status = 'UNPAID' AND paid_at IS NULL AND payment_mode IS NULL)");
                    table.CheckConstraint("chk_consult_fee_nonneg", "consultation_fee IS NULL OR consultation_fee >= 0");
                    table.CheckConstraint("chk_consult_finalized", "status != 'FINALIZED' OR (finalized_at IS NOT NULL AND currency_code IS NOT NULL)");
                    table.CheckConstraint("chk_consult_med_nonneg", "medicine_charge IS NULL OR medicine_charge >= 0");
                    table.CheckConstraint("chk_consult_paid", "payment_status != 'PAID' OR (paid_at IS NOT NULL AND (payment_mode IS NOT NULL OR COALESCE(consultation_fee, 0) + COALESCE(medicine_charge, 0) - discount_amount = 0))");
                    table.CheckConstraint("chk_consult_pay_mode", "payment_mode IS NULL OR payment_mode IN ('CASH', 'UPI', 'CARD', 'OTHER')");
                    table.CheckConstraint("chk_consult_pay_status", "payment_status IN ('PAID', 'UNPAID', 'WAIVED')");
                    table.CheckConstraint("chk_consult_status", "status IN ('DRAFT', 'FINALIZED')");
                    table.CheckConstraint("chk_consult_unpaid", "payment_status != 'UNPAID' OR (paid_at IS NULL AND payment_mode IS NULL)");
                    table.CheckConstraint("chk_consult_waived", "payment_status != 'WAIVED' OR (paid_at IS NULL AND payment_mode IS NULL)");
                    table.ForeignKey(
                        name: "FK_consultations_appointments_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_consultations_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notification_outbox",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    appointment_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    idempotency_key = table.Column<string>(type: "TEXT", nullable: false),
                    channel = table.Column<string>(type: "TEXT", nullable: false),
                    provider_mode = table.Column<string>(type: "TEXT", nullable: false),
                    recipient_type = table.Column<string>(type: "TEXT", nullable: false),
                    recipient_address = table.Column<string>(type: "TEXT", nullable: true),
                    template_code = table.Column<string>(type: "TEXT", nullable: false),
                    payload_json = table.Column<string>(type: "TEXT", nullable: false),
                    attachment_local_path = table.Column<string>(type: "TEXT", nullable: true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    attempt_count = table.Column<int>(type: "INTEGER", nullable: false),
                    provider_message_id = table.Column<string>(type: "TEXT", nullable: true),
                    last_error = table.Column<string>(type: "TEXT", nullable: true),
                    next_attempt_at = table.Column<string>(type: "TEXT", nullable: true),
                    sent_at = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_outbox", x => x.id);
                    table.CheckConstraint("chk_outbox_attempts", "attempt_count >= 0");
                    table.CheckConstraint("chk_outbox_channel", "channel IN ('WHATSAPP', 'EMAIL')");
                    table.CheckConstraint("chk_outbox_pair", "(channel = 'WHATSAPP' AND provider_mode IN ('WA_ME_LINK', 'META_CLOUD_API', 'MOCK_LOG', 'DISABLED')) OR (channel = 'EMAIL' AND provider_mode IN ('SMTP', 'MOCK_LOG', 'DISABLED'))");
                    table.CheckConstraint("chk_outbox_provider", "provider_mode IN ('WA_ME_LINK', 'META_CLOUD_API', 'SMTP', 'MOCK_LOG', 'DISABLED')");
                    table.CheckConstraint("chk_outbox_recip_addr", "status = 'DISABLED' OR (recipient_address IS NOT NULL AND length(trim(recipient_address)) > 0)");
                    table.CheckConstraint("chk_outbox_recip_type", "recipient_type IN ('PATIENT', 'MANUAL_EXPORT')");
                    table.CheckConstraint("chk_outbox_status", "status IN ('PENDING', 'LINK_READY', 'SENT', 'SENT_MANUAL', 'MOCK_SENT', 'DISABLED', 'SUPERSEDED', 'FAILED', 'DEAD_LETTER')");
                    table.CheckConstraint("chk_outbox_template", "template_code IN ('APPT_BOOKED', 'APPT_RESCHEDULED', 'APPT_CONFIRMED', 'APPT_CANCELLED', 'APPT_REMINDER', 'REPORT_PDF', 'ANALYTICS_REPORT')");
                    table.ForeignKey(
                        name: "FK_notification_outbox_appointments_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "clinical_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    report_code = table.Column<string>(type: "TEXT", nullable: false),
                    consultation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    report_snapshot_json = table.Column<string>(type: "TEXT", nullable: false),
                    local_file_path = table.Column<string>(type: "TEXT", nullable: false),
                    paper_size = table.Column<string>(type: "TEXT", nullable: false),
                    sha256_hash = table.Column<string>(type: "TEXT", nullable: false),
                    generated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_reports", x => x.id);
                    table.CheckConstraint("chk_report_paper", "paper_size IN ('A4', 'A5')");
                    table.ForeignKey(
                        name: "FK_clinical_reports_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "consultation_addendums",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    consultation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    author_name = table.Column<string>(type: "TEXT", nullable: false),
                    note_text = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consultation_addendums", x => x.id);
                    table.ForeignKey(
                        name: "FK_consultation_addendums_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "prescription_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    consultation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    medicine_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    medicine_name_snapshot = table.Column<string>(type: "TEXT", nullable: false),
                    unit_snapshot = table.Column<string>(type: "TEXT", nullable: false),
                    unit_price_snapshot = table.Column<long>(type: "INTEGER", nullable: true),
                    dispensing_source = table.Column<string>(type: "TEXT", nullable: false),
                    dosage = table.Column<string>(type: "TEXT", nullable: true),
                    frequency = table.Column<string>(type: "TEXT", nullable: true),
                    route = table.Column<string>(type: "TEXT", nullable: true),
                    duration = table.Column<string>(type: "TEXT", nullable: true),
                    instructions = table.Column<string>(type: "TEXT", nullable: true),
                    quantity_prescribed = table.Column<long>(type: "INTEGER", nullable: false),
                    quantity_dispensed = table.Column<long>(type: "INTEGER", nullable: false),
                    stock_deducted = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_prescription_items", x => x.id);
                    table.CheckConstraint("chk_rx_deducted_pos", "stock_deducted = 0 OR quantity_dispensed > 0");
                    table.CheckConstraint("chk_rx_external", "dispensing_source != 'EXTERNAL_PHARMACY' OR (stock_deducted = 0 AND quantity_dispensed = 0 AND unit_price_snapshot IS NULL)");
                    table.CheckConstraint("chk_rx_in_clinic_med", "dispensing_source != 'IN_CLINIC' OR medicine_id IS NOT NULL");
                    table.CheckConstraint("chk_rx_qty_disp", "quantity_dispensed >= 0 AND quantity_dispensed <= quantity_prescribed");
                    table.CheckConstraint("chk_rx_qty_presc", "quantity_prescribed > 0");
                    table.CheckConstraint("chk_rx_source", "dispensing_source IN ('IN_CLINIC', 'EXTERNAL_PHARMACY')");
                    table.ForeignKey(
                        name: "FK_prescription_items_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_prescription_items_medicines_medicine_id",
                        column: x => x.medicine_id,
                        principalTable: "medicines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    medicine_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    tx_type = table.Column<string>(type: "TEXT", nullable: false),
                    quantity_delta = table.Column<long>(type: "INTEGER", nullable: false),
                    balance_after = table.Column<long>(type: "INTEGER", nullable: false),
                    reference_consultation_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    reference_prescription_item_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    batch_number = table.Column<string>(type: "TEXT", nullable: true),
                    expiry_date = table.Column<string>(type: "TEXT", nullable: true),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_transactions", x => x.id);
                    table.CheckConstraint("chk_stx_balance_nonneg", "balance_after >= 0");
                    table.CheckConstraint("chk_stx_reason", "tx_type NOT IN ('MANUAL_ADJUSTMENT_IN', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF', 'RETURN_REVERSAL') OR (reason IS NOT NULL AND length(trim(reason)) > 0)");
                    table.CheckConstraint("chk_stx_rx_refs", "tx_type NOT IN ('DISPENSED_OUT', 'RETURN_REVERSAL') OR (reference_prescription_item_id IS NOT NULL AND reference_consultation_id IS NOT NULL)");
                    table.CheckConstraint("chk_stx_sign", "(tx_type IN ('RESTOCK_IN', 'MANUAL_ADJUSTMENT_IN', 'RETURN_REVERSAL') AND quantity_delta > 0) OR (tx_type IN ('DISPENSED_OUT', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF') AND quantity_delta < 0)");
                    table.CheckConstraint("chk_stx_type", "tx_type IN ('RESTOCK_IN', 'DISPENSED_OUT', 'MANUAL_ADJUSTMENT_IN', 'MANUAL_ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF', 'RETURN_REVERSAL')");
                    table.ForeignKey(
                        name: "FK_stock_transactions_consultations_reference_consultation_id",
                        column: x => x.reference_consultation_id,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_stock_transactions_medicines_medicine_id",
                        column: x => x.medicine_id,
                        principalTable: "medicines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_stock_transactions_prescription_items_reference_prescription_item_id",
                        column: x => x.reference_prescription_item_id,
                        principalTable: "prescription_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_date",
                table: "appointments",
                column: "scheduled_start_utc");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_patient_id",
                table: "appointments",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_entity_date",
                table: "audit_logs",
                columns: new[] { "entity_type", "entity_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_clinical_reports_consultation_id",
                table: "clinical_reports",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_reports_report_code",
                table: "clinical_reports",
                column: "report_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_consultation_addendums_consultation_id",
                table: "consultation_addendums",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "IX_consultations_appointment_id",
                table: "consultations",
                column: "appointment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consultations_finalized_at",
                table: "consultations",
                column: "finalized_at");

            migrationBuilder.CreateIndex(
                name: "ix_consultations_patient_date",
                table: "consultations",
                columns: new[] { "patient_id", "finalized_at" });

            migrationBuilder.CreateIndex(
                name: "ix_medicines_name",
                table: "medicines",
                column: "generic_name");

            migrationBuilder.CreateIndex(
                name: "IX_medicines_sku",
                table: "medicines",
                column: "sku",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_appointment_id",
                table: "notification_outbox",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_pending_poll",
                table: "notification_outbox",
                column: "next_attempt_at",
                filter: "status IN ('PENDING', 'FAILED')");

            migrationBuilder.CreateIndex(
                name: "ux_outbox_idempotency_key",
                table: "notification_outbox",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_name",
                table: "patients",
                column: "full_name");

            migrationBuilder.CreateIndex(
                name: "IX_patients_patient_code",
                table: "patients",
                column: "patient_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_phone",
                table: "patients",
                column: "phone_e164");

            migrationBuilder.CreateIndex(
                name: "IX_prescription_items_consultation_id",
                table: "prescription_items",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "IX_prescription_items_medicine_id",
                table: "prescription_items",
                column: "medicine_id");

            migrationBuilder.CreateIndex(
                name: "IX_stock_transactions_reference_consultation_id",
                table: "stock_transactions",
                column: "reference_consultation_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_tx_medicine_date",
                table: "stock_transactions",
                columns: new[] { "medicine_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_stock_tx_single_reversal",
                table: "stock_transactions",
                column: "reference_prescription_item_id",
                unique: true,
                filter: "tx_type = 'RETURN_REVERSAL'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "clinic_settings");

            migrationBuilder.DropTable(
                name: "clinical_reports");

            migrationBuilder.DropTable(
                name: "consultation_addendums");

            migrationBuilder.DropTable(
                name: "counters");

            migrationBuilder.DropTable(
                name: "notification_outbox");

            migrationBuilder.DropTable(
                name: "stock_transactions");

            migrationBuilder.DropTable(
                name: "prescription_items");

            migrationBuilder.DropTable(
                name: "consultations");

            migrationBuilder.DropTable(
                name: "medicines");

            migrationBuilder.DropTable(
                name: "appointments");

            migrationBuilder.DropTable(
                name: "patients");
        }
    }
}
