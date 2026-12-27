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
        Assert.True(raw.IsEncrypted);
        Assert.NotEqual("super-secret-pass", raw.ValueText);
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
}
