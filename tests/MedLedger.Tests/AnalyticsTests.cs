using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;
using Xunit;

namespace MedLedger.Tests;

public class AnalyticsTests
{
    [Fact]
    public async Task Analytics_Computes_Stock_Patients_And_Earnings()
    {
        using var fx = new TestFixture();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Neha Kapoor", null, false, "FEMALE", null, "+919800000004",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Checkup", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Routine", "Healthy", null, null, 400m, 0m, 0m, "PAID", "CASH", []));

        var stock = await fx.Analytics.GetStockAnalyticsAsync(today, today);
        var patients = await fx.Analytics.GetPatientAnalyticsAsync(today, today);
        var earnings = await fx.Analytics.GetEarningsAnalyticsAsync(today, today, "INR");

        Assert.Equal(0, stock.DispenseTx);
        Assert.Equal(1, patients.TotalVisits);
        Assert.Equal(1, patients.NewPatients);
        Assert.Equal(0, patients.ReturningPatients);
        Assert.Equal(400m, earnings.TotalRevenue);
        Assert.Equal(400m, earnings.AvgRevenuePerVisit);
    }

    [Fact]
    public async Task Analytics_Tiers_Stock_Identifies_Returning_Patients_And_Generates_Insights()
    {
        using var fx = new TestFixture();
        var today = DateOnly.FromDateTime(DateTime.Now);

        var m1 = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "A-1", "Med A", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        var m2 = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "A-2", "Med B", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "A-3", "Med Dormant", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m));
        await fx.Inventory.RestockAsync(m1.Id, new RestockCommand(50m, "TABLET", "B1", null, null));
        await fx.Inventory.RestockAsync(m2.Id, new RestockCommand(50m, "TABLET", "B1", null, null));

        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Return Patient", null, false, "MALE", null, "+919888888888",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        // Prior visit yesterday so today counts as returning
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        var a0 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, yesterday, 15, "Init", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a0.Id, "CHECKED_IN");
        var c0 = (await fx.Consultations.GetOrCreateDraftAsync(a0.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c0.Id, new SaveConsultationCommand(
            null, "Init", "Flu", null, null, 200m, 0m, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, m1.Id, m1.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 2m, 2m)]));
        // Backdate finalized/paid timestamp to yesterday
        c0.FinalizedAt = UtcTime.FormatUtc(yesterday);
        c0.PaidAt = c0.FinalizedAt;
        await fx.Db.SaveChangesAsync();

        // Today's visit dispensing m1 and m2
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Follow-up", null, false, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var c1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c1.Id, new SaveConsultationCommand(
            null, "Follow-up", "Flu", null, null, 300m, null, 0m, "PAID", "UPI",
            [
                new PrescriptionItemDraft(null, m1.Id, m1.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 4m, 4m),
                new PrescriptionItemDraft(null, m2.Id, m2.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 2m, 2m)
            ]));

        var stock = await fx.Analytics.GetStockAnalyticsAsync(today, today);
        Assert.Equal(1, stock.MostCount);
        Assert.Equal(1, stock.LeastCount);
        Assert.Equal(1, stock.DormantCount);

        var pts = await fx.Analytics.GetPatientAnalyticsAsync(today, today);
        Assert.Equal(1, pts.ReturningPatients);
        Assert.Equal(0, pts.NewPatients);

        var insights = await fx.Analytics.GetClinicInsightsAsync(today, today, "INR");
        Assert.NotEmpty(insights);
        Assert.Contains(insights, s => s.Contains("dormant", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Analytics_Exports_Csv_Pdf_And_Emails_Summary()
    {
        using var fx = new TestFixture();
        var today = DateOnly.FromDateTime(DateTime.Now);

        foreach (var tab in new[] { "STOCK", "PATIENTS", "EARNINGS" })
        {
            var csv = Path.Combine(fx.Paths.RootDirectory, $"{tab}.csv");
            var pdf = Path.Combine(fx.Paths.RootDirectory, $"{tab}.pdf");
            Assert.True((await fx.Analytics.ExportCsvAsync(tab, today, today, csv, "INR")).IsSuccess);
            Assert.True(File.Exists(csv) && new FileInfo(csv).Length > 0);
            Assert.True((await fx.Analytics.ExportPdfAsync(tab, today, today, pdf, "INR")).IsSuccess);
            Assert.True(File.Exists(pdf) && new FileInfo(pdf).Length > 500);
        }

        Assert.Equal("INVALID_TAB", (await fx.Analytics.ExportCsvAsync("NOPE", today, today, Path.Combine(fx.Paths.RootDirectory, "x.csv"))).Error?.Code);
        Assert.Equal("INVALID_TAB", (await fx.Analytics.ExportPdfAsync("NOPE", today, today, Path.Combine(fx.Paths.RootDirectory, "x.pdf"))).Error?.Code);

        var sent = await fx.Analytics.EmailSummaryAsync("EARNINGS", today, today, "owner@example.com", "INR");
        Assert.True(sent.IsSuccess);
        var row = await fx.Db.NotificationOutbox.FindAsync(sent.Value!.Id);
        Assert.Equal("MOCK_SENT", row!.Status);
        // Temporary attachment is cleaned up after send
        Assert.False(File.Exists(fx.Paths.ResolveRelative(row.AttachmentLocalPath!)));
    }
}
