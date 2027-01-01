using MedLedger.Core.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MedLedger.Tests;

public class PatientAndAppointmentTests
{
    [Fact]
    public async Task Patient_Create_Generates_Sequence_Code_And_Warns_Duplicate()
    {
        using var fx = new TestFixture();

        var r1 = await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Asha Nair", "1990-05-10", false, "FEMALE", "O+", "+919876543210",
            null, "asha@example.com", null, null, null, null, null, null, "WHATSAPP", true));
        Assert.True(r1.IsSuccess);
        Assert.Equal("PAT-000001", r1.Value!.Patient.PatientCode);
        Assert.False(r1.Value.DuplicateWarning);
        Assert.NotNull(r1.Value.Patient.WhatsappConsentAt);
        Assert.NotNull(r1.Value.Patient.EmailConsentAt);

        var r2 = await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Asha Nair", "1990-05-10", false, "FEMALE", null, "+919876543210",
            null, null, null, null, null, null, null, null, "WHATSAPP", false));
        Assert.True(r2.IsSuccess);
        Assert.Equal("PAT-000002", r2.Value!.Patient.PatientCode);
        Assert.True(r2.Value.DuplicateWarning);
    }

    [Fact]
    public async Task Patient_Validation_Rejects_Invalid_Inputs()
    {
        using var fx = new TestFixture();

        Assert.False((await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "", null, false, "FEMALE", null, "+919800000010",
            null, null, null, null, null, null, null, null, "NONE", false))).IsSuccess);

        Assert.False((await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Valid Name", null, false, "UNKNOWN", null, "+919800000010",
            null, null, null, null, null, null, null, null, "NONE", false))).IsSuccess);

        Assert.False((await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Valid Name", null, false, "FEMALE", null, "+919800000010",
            null, null, null, null, null, null, null, null, "SMS", false))).IsSuccess);

        // Email opt-in requires email
        Assert.False((await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Valid Name", null, false, "FEMALE", null, "+919800000010",
            null, null, null, null, null, null, null, null, "NONE", true))).IsSuccess);
    }

    [Fact]
    public async Task Patient_Update_Archive_Restore_And_Search_Work()
    {
        using var fx = new TestFixture();
        var p1 = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Kavya Menon", "1992-04-12", false, "FEMALE", "A+", "+919811111111",
            null, "kavya@example.com", "Old Addr", null, null, "Penicillin", null, null, "WHATSAPP", true))).Value!.Patient;
        await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Arjun Singh", null, false, "MALE", null, "+919822222222",
            null, null, null, null, null, null, null, null, "NONE", false));

        var upd = await fx.Patients.UpdateAsync(p1.Id, new PatientUpsertCommand(
            "Kavya Menon", "1992-04-12", false, "FEMALE", "A+", "+919811111111",
            null, null, "New Addr", "Parent", "+919800000099", "Penicillin", "Asthma", null, "NONE", false));
        Assert.True(upd.IsSuccess);
        Assert.Null(upd.Value!.WhatsappConsentAt);
        Assert.Null(upd.Value.EmailConsentAt);
        Assert.Equal("New Addr", upd.Value.Address);

        Assert.True((await fx.Patients.SetActiveAsync(p1.Id, false)).IsSuccess);
        var activeOnly = await fx.Patients.SearchAsync("Kavya", includeInactive: false);
        Assert.Empty(activeOnly.Items);
        var withInactive = await fx.Patients.SearchAsync("Kavya", includeInactive: true);
        Assert.Single(withInactive.Items);

        Assert.True((await fx.Patients.SetActiveAsync(p1.Id, true)).IsSuccess);
        var actions = await fx.Db.AuditLogs.Select(a => a.Action).ToListAsync();
        Assert.Contains("PATIENT_ARCHIVED", actions);
        Assert.Contains("PATIENT_RESTORED", actions);
    }

    [Fact]
    public async Task Appointment_Overlap_Prevented_And_Reschedule_Supersedes_LinkReady()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Rohan Das", null, false, "MALE", null, "+919800000001",
            null, null, null, null, null, null, null, null, "WHATSAPP", false))).Value!.Patient;

        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(10), TimeSpan.Zero);
        var b1 = await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start, 30, "Fever", null, false, false));
        Assert.True(b1.IsSuccess);

        var overlap = await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start.AddMinutes(15), 15, "Check", null, false, false));
        Assert.False(overlap.IsSuccess);

        var overridden = await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start.AddMinutes(15), 15, "Urgent", null, true, true));
        Assert.True(overridden.IsSuccess);

        var resched = await fx.Appointments.RescheduleAsync(b1.Value!.Id, start.AddHours(2), start.AddHours(2).AddMinutes(30));
        Assert.True(resched.IsSuccess);
        Assert.Equal(2, resched.Value!.Version);

        var outboxRows = await fx.Db.NotificationOutbox.OrderBy(o => o.CreatedAt).ToListAsync();
        Assert.Contains(outboxRows, r => r.Status == "SUPERSEDED" && r.TemplateCode == "APPT_BOOKED");
        Assert.Contains(outboxRows, r => r.Status == "LINK_READY" && r.TemplateCode == "APPT_RESCHEDULED");
    }

    [Fact]
    public async Task UpdateAsync_Edits_Details_Without_Rescheduling_And_Blocks_TimeChange_After_CheckIn()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Meera Patel", null, false, "FEMALE", null, "+919844444444",
            null, null, null, null, null, null, null, null, "WHATSAPP", false))).Value!.Patient;

        var start = new DateTimeOffset(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start, 15, "Fever", null, false, false))).Value!;
        var exactStart = MedLedger.SharedKernel.UtcTime.ParseUtc(appt.ScheduledStartUtc);

        // Editing details only (same slot) must NOT emit APPT_RESCHEDULED
        var detailsOnly = await fx.Appointments.UpdateAsync(appt.Id, new UpdateAppointmentCommand(exactStart, 15, "High fever & cough", "Bring lab report"));
        Assert.True(detailsOnly.IsSuccess);
        Assert.Equal("High fever & cough", detailsOnly.Value!.ChiefComplaint);
        Assert.Equal("Bring lab report", detailsOnly.Value.InternalNotes);
        Assert.DoesNotContain(await fx.Db.NotificationOutbox.ToListAsync(), o => o.TemplateCode == "APPT_RESCHEDULED");

        // Changing time slot enqueues APPT_RESCHEDULED
        var moved = await fx.Appointments.UpdateAsync(appt.Id, new UpdateAppointmentCommand(exactStart.AddHours(1), 30, "Follow-up", "Updated note"));
        Assert.True(moved.IsSuccess);
        Assert.Equal("Follow-up", moved.Value!.ChiefComplaint);
        Assert.Contains(await fx.Db.NotificationOutbox.ToListAsync(), o => o.TemplateCode == "APPT_RESCHEDULED");

        // After check-in, details stay editable while time slot change is blocked
        Assert.True((await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN")).IsSuccess);
        var afterCheckInDetails = await fx.Appointments.UpdateAsync(appt.Id, new UpdateAppointmentCommand(exactStart.AddHours(1), 30, "Updated after check-in", "Ready"));
        Assert.True(afterCheckInDetails.IsSuccess);
        Assert.Equal("Updated after check-in", afterCheckInDetails.Value!.ChiefComplaint);

        var blockedMove = await fx.Appointments.UpdateAsync(appt.Id, new UpdateAppointmentCommand(exactStart.AddHours(2), 30, "Moved", null));
        Assert.False(blockedMove.IsSuccess);
        Assert.Equal("INVALID_TRANSITION", blockedMove.Error!.Code);
    }

    [Fact]
    public async Task Appointment_Status_Transitions_And_Todays_Reminders_Work()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Sana Khan", null, false, "FEMALE", null, "+919833333333",
            null, null, null, null, null, null, null, null, "WHATSAPP", false))).Value!.Patient;

        var todayLocal = DateOnly.FromDateTime(DateTime.Now);
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Checkup", null, false, false))).Value!;

        var reminders = await fx.Appointments.GetTodaysRemindersAsync();
        Assert.Single(reminders);
        var linkRes = await fx.Appointments.OpenPatientWhatsAppLinkAsync(reminders[0].Id);
        Assert.True(linkRes.IsSuccess);
        Assert.StartsWith("https://wa.me/919833333333", linkRes.Value);

        // Confirm enqueues APPT_CONFIRMED
        Assert.True((await fx.Appointments.UpdateStatusAsync(appt.Id, "CONFIRMED")).IsSuccess);
        var sched = await fx.Appointments.GetScheduleAsync(todayLocal);
        Assert.Single(sched);
        Assert.Single(await fx.Appointments.GetByPatientAsync(p.Id));

        // Transition to NO_SHOW; further transitions disallowed
        Assert.True((await fx.Appointments.UpdateStatusAsync(appt.Id, "NO_SHOW")).IsSuccess);
        Assert.False((await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN")).IsSuccess);
        Assert.False((await fx.Appointments.RescheduleAsync(appt.Id, DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddHours(2))).IsSuccess);
    }

    [Fact]
    public async Task CheckedIn_Cancelled_AutoDiscards_Draft_Consultation()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Meera Rao", null, false, "FEMALE", null, "+919800000002",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(11), TimeSpan.Zero);
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start, 15, "Cough", null, false, false))).Value!;
        Assert.True((await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN")).IsSuccess);

        var draft = await fx.Consultations.GetOrCreateDraftAsync(appt.Id);
        Assert.True(draft.IsSuccess);

        var cancel = await fx.Appointments.UpdateStatusAsync(appt.Id, "CANCELLED");
        Assert.True(cancel.IsSuccess);

        var reload = await fx.Consultations.GetByIdAsync(draft.Value!.Id);
        Assert.False(reload.IsSuccess);
    }

    [Fact]
    public async Task GetPatientsWithUnpaidConsultations_Returns_Only_Patients_With_Finalized_Unpaid()
    {
        using var fx = new TestFixture();
        var unpaidPatient = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Unpaid One", null, false, "MALE", null, "+919899999901",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var paidPatient = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Paid One", null, false, "FEMALE", null, "+919899999902",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(unpaidPatient.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var c1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c1.Id, new SaveConsultationCommand(null, "Fever", "Viral", null, null, 300m, 0m, 0m, "UNPAID", null, []));

        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(paidPatient.Id, DateTimeOffset.UtcNow, 15, "Check", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a2.Id, "CHECKED_IN");
        var c2 = (await fx.Consultations.GetOrCreateDraftAsync(a2.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c2.Id, new SaveConsultationCommand(null, "Check", "Ok", null, null, 300m, 0m, 0m, "PAID", "CASH", []));

        var unpaid = await fx.Patients.GetPatientsWithUnpaidConsultationsAsync();
        Assert.Contains(unpaidPatient.Id, unpaid);
        Assert.DoesNotContain(paidPatient.Id, unpaid);

        // Settling removes patient from unpaid set
        await fx.Consultations.UpdatePaymentAsync(c1.Id, "PAID", "UPI");
        Assert.Empty(await fx.Patients.GetPatientsWithUnpaidConsultationsAsync());
    }

    [Fact]
    public async Task GetHistory_Excludes_Draft_Consultations_And_Orders_Newest_First()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "History Patient", null, false, "FEMALE", null, "+919899999903",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        var t1 = DateTimeOffset.UtcNow.AddDays(-2);
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, t1, 15, "Old visit", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var c1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c1.Id, new SaveConsultationCommand(null, "Old", "Cold", null, null, 200m, 0m, 0m, "PAID", "CASH", []));
        c1.FinalizedAt = MedLedger.SharedKernel.UtcTime.FormatUtc(t1);
        await fx.Db.SaveChangesAsync();

        var t2 = DateTimeOffset.UtcNow.AddDays(-1);
        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, t2, 15, "New visit", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a2.Id, "CHECKED_IN");
        var c2 = (await fx.Consultations.GetOrCreateDraftAsync(a2.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c2.Id, new SaveConsultationCommand(null, "New", "Flu", null, null, 300m, 0m, 0m, "PAID", "UPI", []));
        c2.FinalizedAt = MedLedger.SharedKernel.UtcTime.FormatUtc(t2);
        await fx.Db.SaveChangesAsync();

        // Draft visit must NOT appear in history
        var a3 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Draft visit", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a3.Id, "CHECKED_IN");
        await fx.Consultations.GetOrCreateDraftAsync(a3.Id);

        var hist = await fx.Patients.GetHistoryAsync(p.Id);
        Assert.True(hist.IsSuccess);
        Assert.Equal(2, hist.Value!.Count);
        Assert.Equal("Flu", hist.Value[0].DiagnosisSummary);
        Assert.Equal("Cold", hist.Value[1].DiagnosisSummary);
    }

    [Fact]
    public async Task Patient_CsvExport_And_Import_RoundTrips_Deduplicates_And_Validates()
    {
        using var fx = new TestFixture();
        await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Asha Rao", "1990-05-12", false, "FEMALE", "B+", "+919811112222",
            null, "asha@example.com", "12, MG Road\nApt \"4B\"", null, null,
            "Penicillin, Dust", "Asthma", "Prefers morning", "WHATSAPP", true));

        var exportPath = Path.Combine(Path.GetTempPath(), $"medledger-pts-exp-{Guid.NewGuid():N}.csv");
        var importPath = Path.Combine(Path.GetTempPath(), $"medledger-pts-imp-{Guid.NewGuid():N}.csv");
        try
        {
            var exp = await fx.Patients.ExportPatientsCsvAsync(exportPath, includeInactive: true);
            Assert.True(exp.IsSuccess);
            Assert.Equal(1, exp.Value);

            // Re-importing exported file skips duplicate cleanly
            var reimp = await fx.Patients.ImportPatientsCsvAsync(exportPath);
            Assert.True(reimp.IsSuccess);
            Assert.Equal(0, reimp.Value!.ImportedCount);
            Assert.Equal(1, reimp.Value.SkippedCount);

            // Import into a second fresh DB (round-trip preserves quoted commas/quotes/newlines + flexible DOB + skips invalid)
            using var fx2 = new TestFixture();
            var roundTrip = await fx2.Patients.ImportPatientsCsvAsync(exportPath);
            Assert.True(roundTrip.IsSuccess);
            Assert.Equal(1, roundTrip.Value!.ImportedCount);
            Assert.Equal(0, roundTrip.Value.SkippedCount);

            var imported = (await fx2.Patients.SearchAsync("Asha", 1, 10, true)).Items.Single();
            Assert.Equal("1990-05-12", imported.DateOfBirth);
            Assert.Equal("12, MG Road\nApt \"4B\"", imported.Address);
            Assert.Equal("Penicillin, Dust", imported.Allergies);
            Assert.Equal("WHATSAPP", imported.PreferredChannel);
            Assert.True(imported.EmailOptIn);

            // Custom minimal CSV with flexible DOB + 1 invalid sex row
            await File.WriteAllTextAsync(importPath,
                "full_name,sex,phone_e164,date_of_birth\n" +
                "Rohan Shah,MALE,+919822223333,11/9/05\n" +
                "Bad Row,UNKNOWN,+919833334444,\n");
            var custom = await fx2.Patients.ImportPatientsCsvAsync(importPath);
            Assert.True(custom.IsSuccess);
            Assert.Equal(1, custom.Value!.ImportedCount);
            Assert.Equal(1, custom.Value.SkippedCount);
            Assert.Single(custom.Value.Errors);

            var rohan = (await fx2.Patients.SearchAsync("Rohan", 1, 10, true)).Items.Single();
            Assert.Equal("2005-09-11", rohan.DateOfBirth);
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
            if (File.Exists(importPath)) File.Delete(importPath);
        }
    }
}
