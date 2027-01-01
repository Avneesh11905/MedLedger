using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class AppointmentService(
    MedLedgerDbContext db,
    INotificationAdapterFactory adapterFactory,
    ISettingsService settings) : IAppointmentService
{
    public async Task<IReadOnlyList<Appointment>> GetScheduleAsync(DateOnly localDate, CancellationToken ct = default)
    {
        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(localDate, localDate);
        return await db.Appointments.AsNoTracking()
            .Include(a => a.Patient)
            .Include(a => a.Consultation)
            .Where(a => string.Compare(a.ScheduledStartUtc, startUtc) >= 0 && string.Compare(a.ScheduledStartUtc, endUtc) < 0)
            .OrderBy(a => a.ScheduledStartUtc)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Appointment>> GetByPatientAsync(Guid patientId, CancellationToken ct = default)
    {
        return await db.Appointments.AsNoTracking()
            .Where(a => a.PatientId == patientId)
            .OrderByDescending(a => a.ScheduledStartUtc)
            .ToListAsync(ct);
    }

    public async Task<Result<Appointment>> BookAsync(BookAppointmentCommand cmd, CancellationToken ct = default)
    {
        if (cmd.DurationMinutes <= 0) return Result<Appointment>.Failure("VALIDATION", "Duration must be positive.");
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == cmd.PatientId, ct);
        if (patient is null) return Result<Appointment>.Failure("NOT_FOUND", "Patient not found.");

        var startUtc = UtcTime.FormatUtc(cmd.ScheduledStartUtc);
        var endUtc = UtcTime.FormatUtc(cmd.ScheduledStartUtc.AddMinutes(cmd.DurationMinutes));

        await using var tx = await db.BeginImmediateAsync(ct);
        if (!cmd.AllowOverlapOverride && await HasOverlapAsync(null, startUtc, endUtc, ct))
            return Result<Appointment>.Failure("APPOINTMENT_OVERLAP", "Another active appointment overlaps this time slot.");

        var now = UtcTime.NowUtc();
        string visitType;
        Guid? followUpOfId;
        if (cmd.VisitType is not null)
        {
            visitType = FollowUpRules.NormalizeVisitType(cmd.VisitType);
            followUpOfId = visitType == "FOLLOW_UP" ? cmd.FollowUpOfConsultationId : null;
        }
        else
        {
            (visitType, followUpOfId) = await DetectInitialVisitTypeAsync(cmd.PatientId, ct);
        }

        var appt = new Appointment
        {
            Id = Guid.NewGuid(),
            PatientId = cmd.PatientId,
            ScheduledStartUtc = startUtc,
            ScheduledEndUtc = endUtc,
            Status = "SCHEDULED",
            Version = 1,
            ChiefComplaint = cmd.ChiefComplaint?.Trim(),
            InternalNotes = cmd.InternalNotes?.Trim(),
            IsWalkIn = cmd.IsWalkIn,
            VisitType = visitType,
            FollowUpOfConsultationId = followUpOfId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Appointments.Add(appt);
        await db.SaveChangesAsync(ct);

        if (patient.PreferredChannel == "WHATSAPP")
            await EnqueuePatientWhatsAppAsync(appt, patient, "APPT_BOOKED", ct);

        await tx.CommitAsync(ct);
        return Result<Appointment>.Success(appt);
    }

    public async Task<Result<Appointment>> RescheduleAsync(Guid id, DateTimeOffset newStartUtc, DateTimeOffset newEndUtc, bool allowOverlapOverride = false, CancellationToken ct = default)
    {
        if (newEndUtc <= newStartUtc) return Result<Appointment>.Failure("VALIDATION", "End time must be after start time.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var appt = await db.Appointments.Include(a => a.Patient).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (appt is null) return Result<Appointment>.Failure("NOT_FOUND", "Appointment not found.");
        if (appt.Status is not ("SCHEDULED" or "CONFIRMED"))
            return Result<Appointment>.Failure("INVALID_TRANSITION", $"Cannot reschedule appointment in status {appt.Status}.");

        var startIso = UtcTime.FormatUtc(newStartUtc);
        var endIso = UtcTime.FormatUtc(newEndUtc);
        if (!allowOverlapOverride && await HasOverlapAsync(id, startIso, endIso, ct))
            return Result<Appointment>.Failure("APPOINTMENT_OVERLAP", "Another active appointment overlaps the new slot.");

        appt.ScheduledStartUtc = startIso;
        appt.ScheduledEndUtc = endIso;
        appt.Version += 1;
        appt.UpdatedAt = UtcTime.NowUtc();

        await SupersedeOldRowsAsync(appt.Id, ct);
        if (appt.Patient?.PreferredChannel == "WHATSAPP")
            await EnqueuePatientWhatsAppAsync(appt, appt.Patient, "APPT_RESCHEDULED", ct);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<Appointment>.Success(appt);
    }

    public async Task<Result<Appointment>> UpdateAsync(Guid id, UpdateAppointmentCommand cmd, CancellationToken ct = default)
    {
        if (cmd.DurationMinutes <= 0)
            return Result<Appointment>.Failure("VALIDATION", "Duration must be greater than zero.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var appt = await db.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Consultation)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (appt is null) return Result<Appointment>.Failure("NOT_FOUND", "Appointment not found.");
        if (appt.Consultation?.Status == "FINALIZED")
            return Result<Appointment>.Failure("INVALID_TRANSITION", "Cannot edit an appointment with a finalized consultation.");
        if (appt.Status is not ("SCHEDULED" or "CONFIRMED" or "CHECKED_IN"))
            return Result<Appointment>.Failure("INVALID_TRANSITION", $"Cannot edit appointment in status {appt.Status}.");

        var startIso = UtcTime.FormatUtc(cmd.ScheduledStartUtc);
        var endIso = UtcTime.FormatUtc(cmd.ScheduledStartUtc.AddMinutes(cmd.DurationMinutes));
        var timeChanged = !string.Equals(appt.ScheduledStartUtc, startIso, StringComparison.Ordinal)
                       || !string.Equals(appt.ScheduledEndUtc, endIso, StringComparison.Ordinal);

        if (timeChanged)
        {
            if (appt.Status is not ("SCHEDULED" or "CONFIRMED"))
                return Result<Appointment>.Failure("INVALID_TRANSITION", "Cannot change the time slot after check-in.");
            if (!cmd.AllowOverlapOverride && await HasOverlapAsync(id, startIso, endIso, ct))
                return Result<Appointment>.Failure("APPOINTMENT_OVERLAP", "Another active appointment overlaps the new slot.");

            appt.ScheduledStartUtc = startIso;
            appt.ScheduledEndUtc = endIso;
        }

        appt.ChiefComplaint = string.IsNullOrWhiteSpace(cmd.ChiefComplaint) ? null : cmd.ChiefComplaint.Trim();
        appt.InternalNotes = string.IsNullOrWhiteSpace(cmd.InternalNotes) ? null : cmd.InternalNotes.Trim();
        if (cmd.VisitType is not null)
        {
            var vt = FollowUpRules.NormalizeVisitType(cmd.VisitType);
            var rootId = vt == "FOLLOW_UP" ? cmd.FollowUpOfConsultationId : null;
            appt.VisitType = vt;
            appt.FollowUpOfConsultationId = rootId;
            if (appt.Consultation is { Status: "DRAFT" } draft)
            {
                draft.VisitType = vt;
                draft.FollowUpOfConsultationId = rootId != draft.Id ? rootId : null;
                draft.UpdatedAt = UtcTime.NowUtc();
            }
        }
        appt.Version += 1;
        appt.UpdatedAt = UtcTime.NowUtc();

        if (timeChanged)
        {
            await SupersedeOldRowsAsync(appt.Id, ct);
            if (appt.Patient?.PreferredChannel == "WHATSAPP")
                await EnqueuePatientWhatsAppAsync(appt, appt.Patient, "APPT_RESCHEDULED", ct);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<Appointment>.Success(appt);
    }

    public async Task<Result<Appointment>> UpdateStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        if (!DomainConstants.ValidAppointmentStatuses.Contains(status))
            return Result<Appointment>.Failure("VALIDATION", "Invalid appointment status.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var appt = await db.Appointments.Include(a => a.Patient).Include(a => a.Consultation).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (appt is null) return Result<Appointment>.Failure("NOT_FOUND", "Appointment not found.");

        var allowed = appt.Status switch
        {
            "SCHEDULED" => status is "CONFIRMED" or "CHECKED_IN" or "CANCELLED" or "NO_SHOW",
            "CONFIRMED" => status is "CHECKED_IN" or "CANCELLED" or "NO_SHOW",
            "CHECKED_IN" => status == "CANCELLED" && appt.Consultation?.Status != "FINALIZED",
            _ => false
        };
        if (!allowed)
            return Result<Appointment>.Failure("INVALID_TRANSITION", $"Cannot transition from {appt.Status} to {status}.");

        if (appt.Status == "CHECKED_IN" && status == "CANCELLED" && appt.Consultation?.Status == "DRAFT")
            db.Consultations.Remove(appt.Consultation);

        appt.Status = status;
        appt.Version += 1;
        appt.UpdatedAt = UtcTime.NowUtc();

        await SupersedeOldRowsAsync(appt.Id, ct);
        if (status is "CONFIRMED" or "CANCELLED" && appt.Patient?.PreferredChannel == "WHATSAPP")
        {
            var template = status == "CONFIRMED" ? "APPT_CONFIRMED" : "APPT_CANCELLED";
            await EnqueuePatientWhatsAppAsync(appt, appt.Patient, template, ct);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<Appointment>.Success(appt);
    }

    public async Task<IReadOnlyList<NotificationOutbox>> GetTodaysRemindersAsync(CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(today, today);
        return await db.NotificationOutbox.AsNoTracking()
            .Include(o => o.Appointment).ThenInclude(a => a!.Patient)
            .Where(o => o.Channel == "WHATSAPP"
                     && o.Status == "LINK_READY"
                     && o.Appointment != null
                     && string.Compare(o.Appointment.ScheduledStartUtc, startUtc) >= 0
                     && string.Compare(o.Appointment.ScheduledStartUtc, endUtc) < 0)
            .OrderBy(o => o.Appointment!.ScheduledStartUtc)
            .ToListAsync(ct);
    }

    public async Task<Result<string>> OpenPatientWhatsAppLinkAsync(Guid outboxId, CancellationToken ct = default)
    {
        var row = await db.NotificationOutbox.AsNoTracking().FirstOrDefaultAsync(x => x.Id == outboxId, ct);
        if (row is null) return Result<string>.Failure("NOT_FOUND", "Notification not found.");
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(row.PayloadJson) ?? [];
        return dict.TryGetValue("clickToChatUrl", out var url) && !string.IsNullOrWhiteSpace(url)
            ? Result<string>.Success(url)
            : Result<string>.Failure("NO_LINK", "No wa.me link available for this entry.");
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var appt = await db.Appointments.Include(a => a.Consultation).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (appt is null) return Result.Failure("NOT_FOUND", "Appointment not found.");
        if (appt.Consultation?.Status == "FINALIZED")
            return Result.Failure("HAS_HISTORY", "Cannot delete an appointment with a finalized consultation.");

        if (appt.Consultation is not null)
            db.Consultations.Remove(appt.Consultation);

        // notification_outbox.appointment_id is ON DELETE SET NULL.
        db.Appointments.Remove(appt);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    private async Task<(string VisitType, Guid? FollowUpOfId)> DetectInitialVisitTypeAsync(Guid patientId, CancellationToken ct)
    {
        var windowDays = FollowUpRules.ParseWindowDays(await settings.GetAsync(SettingsKeys.FollowUpWindowDays, "7", ct));
        if (windowDays <= 0)
            return ("FIRST_VISIT", null);

        var last = await db.Consultations.AsNoTracking()
            .Where(c => c.PatientId == patientId && c.Status == "FINALIZED" && c.FinalizedAt != null)
            .OrderByDescending(c => c.FinalizedAt)
            .FirstOrDefaultAsync(ct);

        if (last is null || !FollowUpRules.IsWithinFollowUpWindow(last.FinalizedAt, last.FollowUpDate, windowDays))
            return ("FIRST_VISIT", null);

        return ("FOLLOW_UP", last.FollowUpOfConsultationId ?? last.Id);
    }

    private Task<bool> HasOverlapAsync(Guid? excludeId, string startUtc, string endUtc, CancellationToken ct)
        => db.Appointments.AsNoTracking().AnyAsync(a =>
            a.Id != excludeId
            && DomainConstants.SlotBlockingStatuses.Contains(a.Status)
            && string.Compare(a.ScheduledStartUtc, endUtc) < 0
            && string.Compare(a.ScheduledEndUtc, startUtc) > 0, ct);

    private async Task SupersedeOldRowsAsync(Guid appointmentId, CancellationToken ct)
    {
        var now = UtcTime.NowUtc();
        var stale = await db.NotificationOutbox
            .Where(o => o.AppointmentId == appointmentId && (o.Status == "LINK_READY" || o.Status == "PENDING" || o.Status == "FAILED" || o.Status == "DEAD_LETTER"))
            .ToListAsync(ct);
        foreach (var s in stale)
        {
            s.Status = "SUPERSEDED";
            s.UpdatedAt = now;
        }
    }

    private async Task EnqueuePatientWhatsAppAsync(Appointment appt, Patient patient, string templateCode, CancellationToken ct)
    {
        var clinic = await settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic", ct);
        var doctor = await settings.GetAsync(SettingsKeys.DoctorName, "Doctor", ct);
        var phone = await settings.GetAsync(SettingsKeys.ClinicPhone, "", ct);
        var localTime = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(appt.ScheduledStartUtc), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt");

        var text = templateCode switch
        {
            "APPT_CANCELLED" => $"Hello {patient.FullName}, your appointment at {clinic} on {localTime} has been cancelled. Contact {phone} to rebook.",
            "APPT_RESCHEDULED" => $"Hello {patient.FullName}, your appointment with {doctor} at {clinic} has been rescheduled to {localTime}.",
            "APPT_CONFIRMED" => $"Hello {patient.FullName}, your appointment with {doctor} at {clinic} on {localTime} is confirmed.",
            _ => $"Hello {patient.FullName}, your appointment with {doctor} at {clinic} is booked for {localTime}. Contact {phone}."
        };

        var dispatcher = await adapterFactory.CreateWhatsAppDispatcherAsync(ct);
        var dispatch = await dispatcher.DispatchAsync(new WhatsAppMessage(patient.PhoneE164, templateCode, text, [patient.FullName, clinic, doctor, localTime]), ct);

        var now = UtcTime.NowUtc();
        var payload = new Dictionary<string, string> { ["body"] = text };
        if (!string.IsNullOrWhiteSpace(dispatch.ClickToChatUrl))
            payload["clickToChatUrl"] = dispatch.ClickToChatUrl;

        var key = $"appt-notify:{appt.Id}:PATIENT:WHATSAPP:{appt.Status}:{appt.Version}:{templateCode}";
        db.NotificationOutbox.Add(new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            AppointmentId = appt.Id,
            IdempotencyKey = key,
            Channel = "WHATSAPP",
            ProviderMode = await settings.GetAsync(SettingsKeys.WaProviderMode, "WA_ME_LINK", ct),
            RecipientType = "PATIENT",
            RecipientAddress = dispatch.Status == "DISABLED" ? null : patient.PhoneE164,
            TemplateCode = templateCode,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = dispatch.Status,
            ProviderMessageId = dispatch.ProviderMessageId,
            LastError = dispatch.Error,
            SentAt = dispatch.Status is "SENT" or "MOCK_SENT" ? now : null,
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync(ct);
    }
}
