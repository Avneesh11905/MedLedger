using System.IO.Compression;
using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Services;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MedLedger.Tests;

public class ReportOutboxAndBackupTests
{
    private sealed class FailingEmailSender : IEmailSender
    {
        public Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default)
            => Task.FromResult(new DispatchResult("FAILED", Error: "Simulated outage"));
    }

    private sealed class FailingAdapterFactory : INotificationAdapterFactory
    {
        public Task<IEmailSender> CreateEmailSenderAsync(CancellationToken ct = default)
            => Task.FromResult<IEmailSender>(new FailingEmailSender());
        public Task<IWhatsAppDispatcher> CreateWhatsAppDispatcherAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task Settings_Encrypts_Secrets_And_RoundTrips_Plaintext()
    {
        using var fx = new TestFixture();
        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.SmtpPassword] = "super-secret-pass",
            [SettingsKeys.WaAccessToken] = "meta-token-123"
        });

        Assert.Equal("super-secret-pass", await fx.Settings.GetAsync(SettingsKeys.SmtpPassword));
        Assert.Equal("meta-token-123", await fx.Settings.GetAsync(SettingsKeys.WaAccessToken));

        var raw = await fx.Db.ClinicSettings.AsNoTracking().SingleAsync(s => s.Key == SettingsKeys.SmtpPassword);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(raw.IsEncrypted);
            Assert.NotEqual("super-secret-pass", raw.ValueText);
        }
        else
        {
            Assert.False(raw.IsEncrypted);
            Assert.Equal("super-secret-pass", raw.ValueText);
        }
    }

    [Fact]
    public async Task ReportPdf_Rejects_Draft_And_Emails_Finalized_Report_Via_Outbox()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Priya Verma", "1991-02-03", false, "FEMALE", null, "+919855555555",
            null, "priya@example.com", null, null, null, null, null, null, "NONE", true))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Check", null, false, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;

        // Draft cannot generate PDF
        Assert.False((await fx.Reports.GeneratePdfAsync(draft.Id)).IsSuccess);

        await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Check", "Healthy", null, null, 300m, 0m, 0m, "PAID", "CASH", [],
            "[{\"Name\":\"ECG\",\"Fee\":150}]"));

        var report = await fx.Reports.GeneratePdfAsync(draft.Id, "A5");
        Assert.True(report.IsSuccess);
        Assert.Equal("A5", report.Value!.PaperSize);
        Assert.Single(await fx.Reports.GetByPatientAsync(p.Id));

        // Preview renders PNG pages without creating extra report rows or failing
        var rptPreview = await fx.Reports.PreviewReportAsync(draft.Id, "A4");
        Assert.True(rptPreview.IsSuccess);
        Assert.NotEmpty(rptPreview.Value!);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, rptPreview.Value![0].Take(4).ToArray());
        Assert.Single(await fx.Reports.GetByPatientAsync(p.Id));

        var invPreview = await fx.Reports.PreviewInvoiceAsync(draft.Id, "A5");
        Assert.True(invPreview.IsSuccess);
        Assert.NotEmpty(invPreview.Value!);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, invPreview.Value![0].Take(4).ToArray());

        // Validation failure for empty email
        Assert.False((await fx.Reports.EmailPdfAsync(report.Value.Id, "")).IsSuccess);

        // Sends via MOCK_LOG outbox
        var emailed = await fx.Reports.EmailPdfAsync(report.Value.Id, "priya@example.com");
        Assert.True(emailed.IsSuccess);
        var row = await fx.Db.NotificationOutbox.FindAsync(emailed.Value!.Id);
        Assert.Equal("MOCK_SENT", row!.Status);

        // Missing file returns FILE_MISSING
        var abs = (await fx.Reports.GetAbsolutePathAsync(report.Value.Id)).Value!;
        File.Delete(abs);
        Assert.Equal("FILE_MISSING", (await fx.Reports.GetAbsolutePathAsync(report.Value.Id)).Error?.Code);

        // Disabled mode blocks email send
        await fx.Settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.EmailProviderMode] = "DISABLED" });
        Assert.Equal("EMAIL_DISABLED", (await fx.Reports.EmailPdfAsync(report.Value.Id, "priya@example.com")).Error?.Code);
    }

    [Fact]
    public async Task InvoicePdf_Rejects_Draft_And_Generates_Sequential_Invoice()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Ritu Sharma", "1990-01-01", false, "FEMALE", null, "+919855555556",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "ECG", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;

        Assert.Equal("INVALID_STATUS", (await fx.Reports.GenerateInvoicePdfAsync(draft.Id)).Error?.Code);

        await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "ECG", "Normal", null, null, 500m, 100m, 50m, "PAID", "UPI", [],
            "[{\"Name\":\"ECG\",\"Fee\":200}]"));

        var inv1 = await fx.Reports.GenerateInvoicePdfAsync(draft.Id, "A4");
        Assert.True(inv1.IsSuccess);
        Assert.Contains($"INV-{DateTime.Now.Year}-000001.pdf", inv1.Value);
        Assert.True(File.Exists(inv1.Value!) && new FileInfo(inv1.Value!).Length > 500);

        var customDest = Path.Combine(fx.Paths.RootDirectory, "custom-invoice.pdf");
        var inv2 = await fx.Reports.GenerateInvoicePdfAsync(draft.Id, "A5", customDest);
        Assert.True(inv2.IsSuccess);
        Assert.Equal(customDest, inv2.Value);
        Assert.True(File.Exists(customDest) && new FileInfo(customDest).Length > 500);
    }

    [Fact]
    public async Task Outbox_MarkWhatsAppSent_And_Retry_To_DeadLetter()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Kiran Bedi", null, false, "FEMALE", null, "+919866666666",
            null, null, null, null, null, null, null, null, "WHATSAPP", false))).Value!.Patient;
        await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Follow-up", null, false, false));

        var waRow = (await fx.Outbox.GetOutboxAsync(channel: "WHATSAPP")).Items.Single();
        Assert.True((await fx.Outbox.MarkWhatsAppSentAsync(waRow.Id)).IsSuccess);
        Assert.Equal("SENT_MANUAL", (await fx.Db.NotificationOutbox.FindAsync(waRow.Id))!.Status);

        // Simulate persistent failures until DEAD_LETTER
        var emailRow = new MedLedger.Core.Entities.NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"fail-test-{Guid.NewGuid():N}",
            Channel = "EMAIL",
            ProviderMode = "SMTP",
            RecipientType = "PATIENT",
            RecipientAddress = "fail@example.com",
            TemplateCode = "REPORT_PDF",
            PayloadJson = "{\"subject\":\"Test\",\"htmlBody\":\"<p>Hi</p>\"}",
            Status = "PENDING",
            AttemptCount = DomainConstants.MaxOutboxRetries,
            CreatedAt = UtcTime.NowUtc(),
            UpdatedAt = UtcTime.NowUtc()
        };
        fx.Db.NotificationOutbox.Add(emailRow);
        await fx.Db.SaveChangesAsync();

        var failingOutbox = new OutboxService(fx.Db, new FailingAdapterFactory(), fx.Paths, NullLogger<OutboxService>.Instance);
        Assert.Equal(1, await failingOutbox.ProcessPendingAsync());

        var reloaded = await fx.Db.NotificationOutbox.AsNoTracking().SingleAsync(o => o.Id == emailRow.Id);
        Assert.Equal("DEAD_LETTER", reloaded.Status);
        Assert.Null(reloaded.NextAttemptAt);
    }

    private sealed class CapturingPdfGenerator : IPdfGenerator
    {
        public InvoicePdfModel? LastInvoice { get; private set; }
        public byte[] GenerateConsultationPdf(ConsultationPdfModel model) => [1, 2, 3];
        public IReadOnlyList<byte[]> RenderConsultationPreviewPages(ConsultationPdfModel model) => [[1, 2, 3]];
        public byte[] GenerateAnalyticsPdf(AnalyticsPdfModel model) => [1, 2, 3];
        public byte[] GeneratePatientHistoryPdf(PatientHistoryPdfModel model) => [1, 2, 3];
        public byte[] GenerateInvoicePdf(InvoicePdfModel model)
        {
            LastInvoice = model;
            return [1, 2, 3];
        }
        public IReadOnlyList<byte[]> RenderInvoicePreviewPages(InvoicePdfModel model)
        {
            LastInvoice = model;
            return [[1, 2, 3]];
        }
    }

    [Fact]
    public async Task InvoicePdf_Itemizes_Dispensed_Medicines_And_Falls_Back_When_Charge_Overridden()
    {
        using var fx = new TestFixture();
        var spy = new CapturingPdfGenerator();
        var reportSvc = new ReportPdfService(fx.Db, fx.Settings, spy, fx.Paths, fx.Outbox);

        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Invoice Patient", "1990-01-01", false, "MALE", null, "+919855555599",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "INV-MED", "Paracetamol", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(50m, "TABLET", "B1", null, null));

        // Case 1: auto medicine charge (4 * 5 = 20) -> itemized
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var c1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c1.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 300m, null, 50m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 4m, 4m)],
            "[{\"Name\":\"ECG\",\"Fee\":100}]"));

        Assert.True((await reportSvc.GenerateInvoicePdfAsync(c1.Id, "A4")).IsSuccess);
        var itemized = spy.LastInvoice!;
        Assert.Equal(3, itemized.Lines.Count);
        Assert.Equal("Consultation Fee", itemized.Lines[0].Description);
        Assert.Equal("₹200.00", itemized.Lines[0].Amount);
        Assert.Equal("ECG", itemized.Lines[1].Description);
        Assert.Equal("₹100.00", itemized.Lines[1].Amount);
        Assert.Equal("Paracetamol", itemized.Lines[2].Description);
        Assert.Equal("4 tabs", itemized.Lines[2].Quantity);
        Assert.Equal("₹20.00", itemized.Lines[2].Amount);
        Assert.Equal("₹320.00", itemized.SubtotalText);
        Assert.Equal("₹50.00", itemized.DiscountText);
        Assert.Equal("₹270.00", itemized.TotalText);

        // Case 2: manually overridden medicine charge (35 != 20) -> single summary line matching override
        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow.AddMinutes(30), 15, "Fever", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a2.Id, "CHECKED_IN");
        var c2 = (await fx.Consultations.GetOrCreateDraftAsync(a2.Id)).Value!;
        await fx.Consultations.FinalizeAsync(c2.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 200m, 35m, 0m, "UNPAID", null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 4m, 4m)]));

        Assert.True((await reportSvc.GenerateInvoicePdfAsync(c2.Id, "A4")).IsSuccess);
        var overridden = spy.LastInvoice!;
        Assert.Equal(2, overridden.Lines.Count);
        Assert.Equal("Medicines & Dispensing", overridden.Lines[1].Description);
        Assert.Equal("₹35.00", overridden.Lines[1].Amount);
        Assert.Equal("₹235.00", overridden.TotalText);
    }

    [Fact]
    public async Task Backup_Restore_Rejects_Invalid_Zip_And_Restores_Valid_Archive()
    {
        using var fx = new TestFixture();
        var badZip = Path.Combine(fx.Paths.RootDirectory, "bad.zip");
        using (var z = ZipFile.Open(badZip, ZipArchiveMode.Create))
        {
            var entry = z.CreateEntry("wrong/file.txt");
            using var w = new StreamWriter(entry.Open());
            await w.WriteAsync("nope");
        }
        Assert.Equal("INVALID_BACKUP", (await fx.Backup.RestoreBackupZipAsync(badZip)).Error?.Code);

        var goodZip = Path.Combine(fx.Paths.RootDirectory, "good.zip");
        await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Saved Patient", null, false, "MALE", null, "+919877777777",
            null, null, null, null, null, null, null, null, "NONE", false));
        Assert.True((await fx.Backup.CreateBackupZipAsync(goodZip)).IsSuccess);

        var restored = await fx.Backup.RestoreBackupZipAsync(goodZip);
        Assert.True(restored.IsSuccess, restored.Error?.Message);
    }

    [Fact]
    public async Task Backup_DailyAutoBackup_Creates_Mirrors_SkipsDuplicate_And_Prunes()
    {
        using var fx = new TestFixture();
        var mirrorDir = Path.Combine(fx.Paths.RootDirectory, "cloud-mirror");
        Directory.CreateDirectory(mirrorDir);
        await fx.Settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.AutoBackupFolder] = mirrorDir });

        // Seed 16 old auto-backups to verify pruning keeps 14 newest.
        var autoDir = Path.Combine(fx.Paths.RootDirectory, "backups");
        Directory.CreateDirectory(autoDir);
        for (var i = 1; i <= 16; i++)
        {
            var oldDate = DateTime.Now.AddDays(-i);
            var oldFile = Path.Combine(autoDir, $"auto-backup-{oldDate:yyyy-MM-dd}.zip");
            File.WriteAllBytes(oldFile, [1, 2, 3]);
            File.SetLastWriteTimeUtc(oldFile, oldDate.ToUniversalTime());
        }

        var first = await fx.Backup.RunDailyAutoBackupAsync();
        Assert.True(first.IsSuccess);
        Assert.NotNull(first.Value);
        Assert.True(File.Exists(first.Value!));
        Assert.True(File.Exists(Path.Combine(mirrorDir, Path.GetFileName(first.Value!))));
        Assert.Equal(14, Directory.GetFiles(autoDir, "auto-backup-*.zip").Length);

        // Second run on the same day is a no-op.
        var second = await fx.Backup.RunDailyAutoBackupAsync();
        Assert.True(second.IsSuccess);
        Assert.Null(second.Value);

        var recent = fx.Backup.ListRecentBackups(mirrorDir);
        Assert.NotEmpty(recent);
        Assert.Equal(Path.GetFileName(first.Value!), recent[0].FileName);
    }
}
