using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class ConsultationService(
    MedLedgerDbContext db,
    ISettingsService settings) : IConsultationService
{
    public async Task<Result<Consultation>> GetOrCreateDraftAsync(Guid appointmentId, CancellationToken ct = default)
    {
        var existing = await db.Consultations
            .Include(c => c.PrescriptionItems)
                .ThenInclude(p => p.StockTransactions)
            .Include(c => c.Treatments)
            .Include(c => c.Addendums)
            .FirstOrDefaultAsync(c => c.AppointmentId == appointmentId, ct);
        if (existing is not null) return Result<Consultation>.Success(existing);

        var appt = await db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId, ct);
        if (appt is null) return Result<Consultation>.Failure("NOT_FOUND", "Appointment not found.");
        if (appt.Status != "CHECKED_IN")
            return Result<Consultation>.Failure("INVALID_STATUS", "Appointment must be CHECKED_IN before starting a consultation.");

        var now = UtcTime.NowUtc();
        var visitType = FollowUpRules.NormalizeVisitType(appt.VisitType);
        var rootId = visitType == "FOLLOW_UP" ? appt.FollowUpOfConsultationId : null;
        var draft = new Consultation
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointmentId,
            PatientId = appt.PatientId,
            Status = "DRAFT",
            VisitType = visitType,
            FollowUpOfConsultationId = rootId,
            ChiefComplaint = appt.ChiefComplaint,
            PaymentStatus = "UNPAID",
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Consultations.Add(draft);
        await db.SaveChangesAsync(ct);
        return Result<Consultation>.Success(draft);
    }

    public async Task<Result<Consultation>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var c = await db.Consultations.AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.PrescriptionItems)
                .ThenInclude(p => p.StockTransactions)
            .Include(x => x.Treatments)
            .Include(x => x.Addendums)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? Result<Consultation>.Failure("NOT_FOUND", "Consultation not found.") : Result<Consultation>.Success(c);
    }

    public async Task<Result<Consultation>> SaveDraftAsync(Guid id, SaveConsultationCommand cmd, CancellationToken ct = default)
    {
        var validationError = ValidateDraftItems(cmd.Items);
        if (validationError is not null)
            return Result<Consultation>.Failure("VALIDATION", validationError);

        await using var tx = await db.BeginImmediateAsync(ct);
        try
        {
            var c = await db.Consultations
                .Include(x => x.PrescriptionItems)
                .Include(x => x.Treatments)
                .FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Result<Consultation>.Failure("NOT_FOUND", "Consultation not found.");
            if (c.Status != "DRAFT") return Result<Consultation>.Failure("IMMUTABLE", "Cannot edit a finalized consultation. Use an addendum.");

            ApplyDraftFields(c, cmd);
            ReplaceDraftItems(c, cmd.Items);
            ReplaceConsultationTreatments(c, cmd.Treatments);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Result<Consultation>.Success(c);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<Result> DiscardDraftAsync(Guid id, CancellationToken ct = default)
    {
        var c = await db.Consultations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Result.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "DRAFT") return Result.Failure("IMMUTABLE", "Cannot discard a finalized consultation.");
        db.Consultations.Remove(c);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<FinalizeConsultationResult>> FinalizeAsync(Guid id, SaveConsultationCommand cmd, CancellationToken ct = default)
    {
        var currency = await settings.GetAsync(SettingsKeys.CurrencyCode, DomainConstants.DefaultCurrency, ct);
        var deltas = new List<StockDelta>();

        var validationError = ValidateDraftItems(cmd.Items);
        if (validationError is not null)
            return Result<FinalizeConsultationResult>.Failure("VALIDATION", validationError);

        await using var tx = await db.BeginImmediateAsync(ct);
        var c = await db.Consultations
            .Include(x => x.Appointment)
            .Include(x => x.PrescriptionItems)
            .Include(x => x.Treatments)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Result<FinalizeConsultationResult>.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "DRAFT") return Result<FinalizeConsultationResult>.Failure("IMMUTABLE", "Consultation is already finalized.");
        if (c.Appointment?.Status != "CHECKED_IN") return Result<FinalizeConsultationResult>.Failure("INVALID_STATUS", "Parent appointment must be CHECKED_IN.");

        Result<FinalizeConsultationResult> Fail(string code, string message)
        {
            db.ChangeTracker.Clear();
            return Result<FinalizeConsultationResult>.Failure(code, message);
        }

        ApplyDraftFields(c, cmd);
        ReplaceDraftItems(c, cmd.Items);
        ReplaceConsultationTreatments(c, cmd.Treatments);

        var now = UtcTime.NowUtc();
        long autoMedChargeMinor = 0;

        foreach (var item in c.PrescriptionItems)
        {
            if (item.DispensingSource == "EXTERNAL_PHARMACY")
            {
                item.QuantityDispensedMilli = 0;
                item.StockDeducted = false;
                item.UnitPriceSnapshotMinor = null;
                continue;
            }

            if (item.MedicineId is null)
                return Fail("VALIDATION", $"In-clinic item '{item.MedicineNameSnapshot}' must link to a catalog medicine.");

            var med = await db.Medicines.FirstOrDefaultAsync(m => m.Id == item.MedicineId.Value, ct);
            if (med is null || !med.IsActive)
                return Fail("INACTIVE_MEDICINE", $"Medicine '{item.MedicineNameSnapshot}' is missing or inactive.");

            if (item.UnitSnapshot != med.BaseUnit)
                return Fail("UNIT_MISMATCH", $"Unit mismatch for '{med.GenericName}'.");

            if (!ScaledMath.IsValidQuantityForUnit(med.BaseUnit, item.QuantityDispensedMilli))
                return Fail("VALIDATION", $"Countable unit '{med.BaseUnit}' requires whole numbers.");

            item.UnitPriceSnapshotMinor = med.UnitPriceMinor;

            if (item.QuantityDispensedMilli == 0)
            {
                item.StockDeducted = false;
                continue;
            }

            if (med.CurrentQuantityMilli < item.QuantityDispensedMilli)
            {
                return Fail(
                    "INSUFFICIENT_STOCK",
                    $"{med.GenericName} has only {ScaledMath.FormatQuantity(med.CurrentQuantityMilli, med.BaseUnit)} available (requested {ScaledMath.FormatQuantity(item.QuantityDispensedMilli, med.BaseUnit)}).");
            }

            med.CurrentQuantityMilli -= item.QuantityDispensedMilli;
            med.UpdatedAt = now;
            item.StockDeducted = true;

            db.StockTransactions.Add(new StockTransaction
            {
                Id = Guid.NewGuid(),
                MedicineId = med.Id,
                TxType = "DISPENSED_OUT",
                QuantityDeltaMilli = -item.QuantityDispensedMilli,
                BalanceAfterMilli = med.CurrentQuantityMilli,
                ReferenceConsultationId = c.Id,
                ReferencePrescriptionItemId = item.Id,
                CreatedAt = now
            });

            if (med.UnitPriceMinor.HasValue)
                autoMedChargeMinor += ScaledMath.ComputeLineChargeMinor(item.QuantityDispensedMilli, med.UnitPriceMinor.Value);

            deltas.Add(new StockDelta(
                med.Id,
                med.GenericName,
                ScaledMath.FromMilliUnits(item.QuantityDispensedMilli),
                ScaledMath.FromMilliUnits(med.CurrentQuantityMilli),
                StockStatus.Compute(med.CurrentQuantityMilli, med.LowThresholdMilli, med.CriticalThresholdMilli)));
        }

        if (!cmd.MedicineCharge.HasValue && autoMedChargeMinor > 0)
            c.MedicineChargeMinor = autoMedChargeMinor;

        // Validate discount bound
        var gross = (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0);
        if (c.DiscountAmountMinor > gross)
            return Fail("VALIDATION", "Discount cannot exceed total fees.");

        c.CurrencyCode = currency;
        c.Status = "FINALIZED";
        c.FinalizedAt = now;
        c.UpdatedAt = now;

        // Optional settlement on finalize
        var payStatus = (cmd.PaymentStatus ?? "UNPAID").ToUpperInvariant();
        if (payStatus == "PAID")
        {
            var net = gross - c.DiscountAmountMinor;
            if (net > 0 && string.IsNullOrWhiteSpace(cmd.PaymentMode))
                return Fail("VALIDATION", "Payment mode is required when marking PAID.");
            c.PaymentStatus = "PAID";
            c.PaymentMode = net > 0 ? cmd.PaymentMode : null;
            c.PaidAt = now;
        }
        else if (payStatus == "WAIVED")
        {
            c.PaymentStatus = "WAIVED";
            c.PaymentMode = null;
            c.PaidAt = null;
        }

        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
            Action = "CONSULTATION_FINALIZED",
            EntityType = "consultation",
            EntityId = c.Id,
            DiffJson = JsonSerializer.Serialize(new { stockDeltasCount = deltas.Count, paymentStatus = c.PaymentStatus }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<FinalizeConsultationResult>.Success(new FinalizeConsultationResult(c, deltas));
    }

    public async Task<Result<ConsultationAddendum>> AddAddendumAsync(Guid consultationId, string noteText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(noteText)) return Result<ConsultationAddendum>.Failure("VALIDATION", "Addendum text is required.");
        var c = await db.Consultations.FirstOrDefaultAsync(x => x.Id == consultationId, ct);
        if (c is null) return Result<ConsultationAddendum>.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "FINALIZED") return Result<ConsultationAddendum>.Failure("INVALID_STATUS", "Addendums apply only to finalized consultations.");

        var now = UtcTime.NowUtc();
        var author = await CounterHelper.GetAuthorFallbackAsync(db, null, ct);
        var addendum = new ConsultationAddendum
        {
            Id = Guid.NewGuid(),
            ConsultationId = consultationId,
            AuthorName = author,
            NoteText = noteText.Trim(),
            CreatedAt = now
        };
        db.ConsultationAddendums.Add(addendum);
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = author,
            Action = "ADDENDUM_ADDED",
            EntityType = "consultation",
            EntityId = consultationId,
            DiffJson = JsonSerializer.Serialize(new { addendumId = addendum.Id }),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return Result<ConsultationAddendum>.Success(addendum);
    }

    public async Task<Result<Consultation>> UpdatePaymentAsync(Guid consultationId, string paymentStatus, string? paymentMode = null, decimal? consultationFee = null, decimal? medicineCharge = null, decimal? discountAmount = null, CancellationToken ct = default, IReadOnlyList<ConsultationTreatmentDraft>? treatmentFees = null)
    {
        var c = await db.Consultations.Include(x => x.Treatments).FirstOrDefaultAsync(x => x.Id == consultationId, ct);
        if (c is null) return Result<Consultation>.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "FINALIZED") return Result<Consultation>.Failure("INVALID_STATUS", "Cannot settle payment on a DRAFT consultation.");

        var oldState = new { c.ConsultationFeeMinor, c.MedicineChargeMinor, c.DiscountAmountMinor, c.PaymentStatus, c.PaymentMode };
        if (consultationFee.HasValue) c.ConsultationFeeMinor = ScaledMath.ToMinorUnits(consultationFee.Value);
        if (medicineCharge.HasValue) c.MedicineChargeMinor = ScaledMath.ToMinorUnits(medicineCharge.Value);
        if (discountAmount.HasValue) c.DiscountAmountMinor = ScaledMath.ToMinorUnits(discountAmount.Value);
        if (treatmentFees is not null && c.Treatments.Count > 0 && treatmentFees.Count == c.Treatments.Count)
        {
            var ordered = c.Treatments.OrderBy(t => t.CreatedAt).ToList();
            for (var i = 0; i < ordered.Count; i++)
                ordered[i].FeeSnapshotMinor = ScaledMath.ToMinorUnits(Math.Max(0m, Math.Round(treatmentFees[i].Fee, 2)));
        }

        var gross = (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0);
        if (c.DiscountAmountMinor < 0 || c.DiscountAmountMinor > gross)
            return Result<Consultation>.Failure("VALIDATION", "Discount must be between 0 and total fees.");

        var now = UtcTime.NowUtc();
        var status = paymentStatus.ToUpperInvariant();
        if (status == "PAID")
        {
            var net = gross - c.DiscountAmountMinor;
            if (net > 0 && string.IsNullOrWhiteSpace(paymentMode))
                return Result<Consultation>.Failure("VALIDATION", "Payment mode is required for non-zero PAID visits.");
            c.PaymentStatus = "PAID";
            c.PaymentMode = net > 0 ? paymentMode : null;
            c.PaidAt = now;
        }
        else if (status is "UNPAID" or "WAIVED")
        {
            c.PaymentStatus = status;
            c.PaymentMode = null;
            c.PaidAt = null;
        }
        else return Result<Consultation>.Failure("VALIDATION", "Invalid payment status.");

        c.UpdatedAt = now;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
            Action = "BILLING_ADJUSTED",
            EntityType = "consultation",
            EntityId = c.Id,
            DiffJson = JsonSerializer.Serialize(new { before = oldState, after = new { c.ConsultationFeeMinor, c.MedicineChargeMinor, c.DiscountAmountMinor, c.PaymentStatus, c.PaymentMode } }),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return Result<Consultation>.Success(c);
    }

    public async Task<IReadOnlyList<string>> GetExternalMedicineNamesAsync(CancellationToken ct = default)
    {
        var names = await db.PrescriptionItems.AsNoTracking()
            .Where(p => p.MedicineId == null && p.DispensingSource == "EXTERNAL_PHARMACY" && p.MedicineNameSnapshot != "")
            .Select(p => p.MedicineNameSnapshot)
            .Distinct()
            .ToListAsync(ct);

        return names
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ApplyDraftFields(Consultation c, SaveConsultationCommand cmd)
    {
        c.VitalsJson = cmd.VitalsJson;
        c.ChiefComplaint = cmd.ChiefComplaint?.Trim();
        c.DiagnosisSummary = cmd.DiagnosisSummary?.Trim();
        c.ClinicalNotes = cmd.ClinicalNotes?.Trim();
        // Legacy column kept for upgrade backfill; new writes live in consultation_treatments.
        c.TreatmentsJson = cmd.Treatments is null ? cmd.TreatmentsJson : null;
        c.FollowUpDate = cmd.FollowUpDate;
        if (cmd.VisitType is not null)
        {
            var vt = string.Equals(cmd.VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase) ? "FOLLOW_UP" : "FIRST_VISIT";
            c.VisitType = vt;
            c.FollowUpOfConsultationId = vt == "FOLLOW_UP" && cmd.FollowUpOfConsultationId != c.Id
                ? cmd.FollowUpOfConsultationId
                : null;
        }
        c.ConsultationFeeMinor = cmd.ConsultationFee.HasValue ? ScaledMath.ToMinorUnits(cmd.ConsultationFee.Value) : null;
        c.MedicineChargeMinor = cmd.MedicineCharge.HasValue ? ScaledMath.ToMinorUnits(cmd.MedicineCharge.Value) : null;
        c.DiscountAmountMinor = ScaledMath.ToMinorUnits(Math.Max(0, cmd.DiscountAmount));
        c.UpdatedAt = UtcTime.NowUtc();
    }

    private void ReplaceConsultationTreatments(Consultation c, IReadOnlyList<ConsultationTreatmentDraft>? drafts)
    {
        if (drafts is null)
            return;

        if (c.Treatments.Count > 0)
        {
            var existing = c.Treatments.ToList();
            db.ConsultationTreatments.RemoveRange(existing);
            c.Treatments.Clear();
        }

        var now = UtcTime.NowUtc();
        foreach (var d in drafts)
        {
            var name = d.Name?.Trim() ?? "";
            if (name.Length == 0) continue;
            var row = new ConsultationTreatment
            {
                Id = Guid.NewGuid(),
                ConsultationId = c.Id,
                TreatmentId = d.TreatmentId,
                NameSnapshot = name,
                FeeSnapshotMinor = ScaledMath.ToMinorUnits(Math.Max(0m, Math.Round(d.Fee, 2))),
                CreatedAt = now
            };
            c.Treatments.Add(row);
            db.ConsultationTreatments.Add(row);
        }
    }

    private static string? ValidateDraftItems(IReadOnlyList<PrescriptionItemDraft> drafts)
    {
        foreach (var d in drafts)
        {
            var name = string.IsNullOrWhiteSpace(d.MedicineName) ? "Medicine" : d.MedicineName.Trim();
            var prescMilli = ScaledMath.ToMilliUnits(d.QuantityPrescribed);
            if (prescMilli <= 0)
                return $"Total Qty for '{name}' must be greater than 0.";

            if (d.DispensingSource != "EXTERNAL_PHARMACY")
            {
                if (d.MedicineId is null)
                    return $"'{name}' is not in clinic stock. Select a clinic medicine or set 'Where to get' to Buy at Pharmacy.";
                var dispMilli = ScaledMath.ToMilliUnits(d.QuantityDispensed);
                if (dispMilli < 0)
                    return $"Given Now for '{name}' cannot be negative.";
                if (dispMilli > prescMilli)
                    return $"Given Now ({d.QuantityDispensed:0.##}) cannot be more than Total Qty ({d.QuantityPrescribed:0.##}) for '{name}'.";
            }
        }
        return null;
    }

    private void ReplaceDraftItems(Consultation c, IReadOnlyList<PrescriptionItemDraft> drafts)
    {
        if (c.PrescriptionItems.Count > 0)
        {
            var existing = c.PrescriptionItems.ToList();
            db.PrescriptionItems.RemoveRange(existing);
            c.PrescriptionItems.Clear();
        }

        var now = UtcTime.NowUtc();
        foreach (var d in drafts)
        {
            var prescMilli = ScaledMath.ToMilliUnits(d.QuantityPrescribed);
            var dispMilli = d.DispensingSource == "EXTERNAL_PHARMACY" ? 0 : ScaledMath.ToMilliUnits(d.QuantityDispensed);
            var item = new PrescriptionItem
            {
                Id = Guid.NewGuid(),
                ConsultationId = c.Id,
                MedicineId = d.MedicineId,
                MedicineNameSnapshot = d.MedicineName.Trim(),
                UnitSnapshot = d.Unit.ToUpperInvariant(),
                DispensingSource = d.DispensingSource,
                Dosage = d.Dosage?.Trim(),
                Frequency = d.Frequency?.Trim(),
                Route = d.Route?.Trim(),
                Duration = d.Duration?.Trim(),
                Instructions = d.Instructions?.Trim(),
                QuantityPrescribedMilli = prescMilli,
                QuantityDispensedMilli = dispMilli,
                StockDeducted = false,
                CreatedAt = now
            };
            c.PrescriptionItems.Add(item);
            db.PrescriptionItems.Add(item);
        }
    }
}
