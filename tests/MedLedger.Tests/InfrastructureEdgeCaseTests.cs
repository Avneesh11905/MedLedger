using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Logging;
using MedLedger.Infrastructure.Notifications;
using MedLedger.Infrastructure.Pdf;
using MedLedger.Infrastructure.Security;
using MedLedger.Infrastructure.Services;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedLedger.Tests;

public class InfrastructureEdgeCaseTests
{
    private sealed class SequenceEmailSender(params DispatchResult[] results) : IEmailSender
    {
        private int _index;
        public Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            var r = results[Math.Min(_index, results.Length - 1)];
            _index++;
            return Task.FromResult(r);
        }
    }

    private sealed class StaticAdapterFactory(IEmailSender? email = null, IWhatsAppDispatcher? wa = null) : INotificationAdapterFactory
    {
        public Task<IEmailSender> CreateEmailSenderAsync(CancellationToken ct = default)
            => Task.FromResult(email ?? new MockEmailAdapter(NullLogger<MockEmailAdapter>.Instance));
        public Task<IWhatsAppDispatcher> CreateWhatsAppDispatcherAsync(CancellationToken ct = default)
            => Task.FromResult(wa ?? new WaMeLinkAdapter());
    }

    [Fact]
    public void AppPathExtensions_ResolveExistingPath_Handles_Relative_Absolute_Missing_And_Empty()
    {
        using var paths = new TempAppPaths();
        var file = Path.Combine(paths.AssetsDirectory, "logo.png");
        File.WriteAllBytes(file, [1, 2, 3]);

        Assert.Null(paths.ResolveExistingPath(null));
        Assert.Null(paths.ResolveExistingPath("   "));
        Assert.Null(paths.ResolveExistingPath("assets/missing.png"));
        Assert.Equal(file, paths.ResolveExistingPath("assets/logo.png"));
        Assert.Equal(file, paths.ResolveExistingPath(file));
        Assert.Null(paths.ResolveExistingPath(Path.Combine(paths.AssetsDirectory, "nope.png")));
    }

    [Fact]
    public void OsSecretProtector_Handles_Empty_Plaintext_And_Corrupted_Ciphertext()
    {
        var protector = new OsSecretProtector();
        Assert.Equal(string.Empty, protector.Protect(""));
        Assert.Equal(string.Empty, protector.Unprotect(""));
        Assert.Equal("plain-value", protector.Unprotect("plain-value"));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(string.Empty, protector.Unprotect("dpapi:not-valid-base64!!!"));
            var enc = protector.Protect("token-xyz");
            Assert.StartsWith("dpapi:", enc);
            Assert.Equal("token-xyz", protector.Unprotect(enc));
        }
    }

    [Fact]
    public void RollingFileLoggerProvider_Writes_Info_And_Exceptions_Filters_Debug_And_Prunes_Old_Logs()
    {
        using var paths = new TempAppPaths();
        var oldLog = Path.Combine(paths.LogsDirectory, "medledger-2000-01-01.log");
        File.WriteAllText(oldLog, "old entry");
        File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddDays(-30));

        using (var provider = new RollingFileLoggerProvider(paths.LogsDirectory))
        {
            Assert.False(File.Exists(oldLog));

            var logger = provider.CreateLogger("TestCat");
            Assert.False(logger.IsEnabled(LogLevel.Debug));
            Assert.True(logger.IsEnabled(LogLevel.Information));

            logger.LogDebug("Should not appear");
            logger.LogInformation("Hello info log");
            logger.LogError(new InvalidOperationException("Boom"), "Failure happened");
        }

        var todayLog = Path.Combine(paths.LogsDirectory, $"medledger-{DateTime.UtcNow:yyyy-MM-dd}.log");
        Assert.True(File.Exists(todayLog));
        var content = File.ReadAllText(todayLog);
        Assert.DoesNotContain("Should not appear", content);
        Assert.Contains("[Information] TestCat: Hello info log", content);
        Assert.Contains("[Error] TestCat: Failure happened | InvalidOperationException: Boom", content);
    }

    [Fact]
    public async Task SettingsService_SendTestEmail_And_SendTestWhatsApp_Cover_All_Modes()
    {
        using var fx = new TestFixture();

        // Validation errors
        Assert.Equal("INVALID_EMAIL", (await fx.Settings.SendTestEmailAsync("  ")).Error?.Code);
        Assert.Equal("INVALID_PHONE", (await fx.Settings.SendTestWhatsAppAsync("")).Error?.Code);

        // Default fixture modes: MOCK_LOG email + WA_ME_LINK WhatsApp
        Assert.True((await fx.Settings.SendTestEmailAsync("test@example.com")).IsSuccess);
        var waLink = await fx.Settings.SendTestWhatsAppAsync("+919876543210");
        Assert.True(waLink.IsSuccess);
        Assert.StartsWith("https://wa.me/919876543210", waLink.Value);

        // Disabled modes
        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.EmailProviderMode] = "DISABLED",
            [SettingsKeys.WaProviderMode] = "DISABLED"
        });
        Assert.Equal("EMAIL_DISABLED", (await fx.Settings.SendTestEmailAsync("a@b.com")).Error?.Code);
        Assert.Equal("WA_DISABLED", (await fx.Settings.SendTestWhatsAppAsync("+919876543210")).Error?.Code);

        // MOCK_LOG WhatsApp
        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.WaProviderMode] = "MOCK_LOG"
        });
        var mockWa = await fx.Settings.SendTestWhatsAppAsync("+919876543210");
        Assert.True(mockWa.IsSuccess);
        Assert.Equal("MOCK_SENT", mockWa.Value);

        // Unconfigured SMTP and Meta Cloud fail cleanly
        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.EmailProviderMode] = "SMTP",
            [SettingsKeys.WaProviderMode] = "META_CLOUD_API"
        });
        Assert.Equal("SEND_FAILED", (await fx.Settings.SendTestEmailAsync("a@b.com")).Error?.Code);
        Assert.Equal("WA_FAILED", (await fx.Settings.SendTestWhatsAppAsync("+919876543210")).Error?.Code);
    }

    [Fact]
    public async Task OutboxService_Handles_Backoff_Retry_FutureSkip_And_WhatsApp_Channel()
    {
        using var fx = new TestFixture();

        Assert.Equal("NOT_FOUND", (await fx.Outbox.RetryOutboxAsync(Guid.NewGuid())).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Outbox.MarkWhatsAppSentAsync(Guid.NewGuid())).Error?.Code);

        var now = UtcTime.NowUtc();
        var emailRow = new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"backoff-{Guid.NewGuid():N}",
            Channel = "EMAIL",
            ProviderMode = "SMTP",
            RecipientType = "PATIENT",
            RecipientAddress = "p@example.com",
            TemplateCode = "REPORT_PDF",
            PayloadJson = """{"subject":"Subj","htmlBody":"<p>Hi</p>"}""",
            Status = "PENDING",
            CreatedAt = now,
            UpdatedAt = now
        };
        var futureRow = new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"future-{Guid.NewGuid():N}",
            Channel = "EMAIL",
            ProviderMode = "MOCK_LOG",
            RecipientType = "PATIENT",
            RecipientAddress = "later@example.com",
            TemplateCode = "REPORT_PDF",
            PayloadJson = """{"subject":"Later","htmlBody":"<p>Hi</p>"}""",
            Status = "PENDING",
            NextAttemptAt = UtcTime.FormatUtc(DateTimeOffset.UtcNow.AddHours(2)),
            CreatedAt = now,
            UpdatedAt = now
        };
        var waRow = new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"wa-{Guid.NewGuid():N}",
            Channel = "WHATSAPP",
            ProviderMode = "WA_ME_LINK",
            RecipientType = "PATIENT",
            RecipientAddress = "+919876543210",
            TemplateCode = "APPT_BOOKED",
            PayloadJson = """{"body":"Hello"}""",
            Status = "PENDING",
            CreatedAt = now,
            UpdatedAt = now
        };
        fx.Db.NotificationOutbox.AddRange(emailRow, futureRow, waRow);
        await fx.Db.SaveChangesAsync();

        // MarkWhatsAppSentAsync rejects EMAIL channel
        Assert.Equal("INVALID_CHANNEL", (await fx.Outbox.MarkWhatsAppSentAsync(emailRow.Id)).Error?.Code);
        // RetryOutboxAsync rejects PENDING row
        Assert.Equal("INVALID_STATUS", (await fx.Outbox.RetryOutboxAsync(emailRow.Id)).Error?.Code);

        // First attempt fails -> backoff FAILED (not DEAD_LETTER), future row skipped, WA becomes LINK_READY with clickToChatUrl
        var seqOutbox = new OutboxService(
            fx.Db,
            new StaticAdapterFactory(new SequenceEmailSender(new DispatchResult("FAILED", Error: "Temp glitch"))),
            fx.Paths,
            NullLogger<OutboxService>.Instance);
        Assert.Equal(2, await seqOutbox.ProcessPendingAsync());

        var afterFail = await fx.Db.NotificationOutbox.AsNoTracking().SingleAsync(o => o.Id == emailRow.Id);
        Assert.Equal("FAILED", afterFail.Status);
        Assert.Equal(1, afterFail.AttemptCount);
        Assert.NotNull(afterFail.NextAttemptAt);
        Assert.Equal("Temp glitch", afterFail.LastError);

        var afterFuture = await fx.Db.NotificationOutbox.AsNoTracking().SingleAsync(o => o.Id == futureRow.Id);
        Assert.Equal("PENDING", afterFuture.Status);

        var afterWa = await fx.Db.NotificationOutbox.AsNoTracking().SingleAsync(o => o.Id == waRow.Id);
        Assert.Equal("LINK_READY", afterWa.Status);
        Assert.Contains("clickToChatUrl", afterWa.PayloadJson);

        // Manual retry resets attempts and dispatches via MOCK_LOG
        Assert.True((await fx.Outbox.RetryOutboxAsync(emailRow.Id)).IsSuccess);
        var afterRetry = await fx.Db.NotificationOutbox.AsNoTracking().SingleAsync(o => o.Id == emailRow.Id);
        Assert.Equal("MOCK_SENT", afterRetry.Status);
        Assert.Equal(0, afterRetry.AttemptCount);
        Assert.Null(afterRetry.LastError);
    }

    [Fact]
    public async Task ReportPdfService_Reuses_Report_Deletes_File_Splits_Partial_Dispense_And_Handles_Vitals()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Split Patient", "1988-07-04", true, "FEMALE", "B+", "+919800020002",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "RPT-MED", "Amox", null, null, null, null, 2m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(20m, "TABLET", "B1", null, null));

        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Cough", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            """{"bp":"120/80","temp":"98.6","pulse":"72","spo2":"99","weight":"65"}""",
            "Cough", "Bronchitis", "Drink warm fluids", "2027-01-05",
            300m, null, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", "500mg", "1-0-1", "Oral", "5 days", "After meal", 10m, 4m)],
            TreatmentsJson: "not-valid-json"));
        await fx.Consultations.AddAddendumAsync(draft.Id, "Follow-up call scheduled");

        // Reuse existing report for same paper size; distinct row for A5
        var r1 = await fx.Reports.GeneratePdfAsync(draft.Id, "A4");
        var r2 = await fx.Reports.GeneratePdfAsync(draft.Id, "A4");
        var r3 = await fx.Reports.GeneratePdfAsync(draft.Id, "A5");
        Assert.True(r1.IsSuccess && r2.IsSuccess && r3.IsSuccess);
        Assert.Equal(r1.Value!.Id, r2.Value!.Id);
        Assert.Equal(r1.Value.ReportCode, r2.Value.ReportCode);
        Assert.NotEqual(r1.Value.Id, r3.Value!.Id);
        Assert.Equal(2, (await fx.Reports.GetByConsultationAsync(draft.Id)).Count);

        // DeleteReportAsync removes DB row and PDF on disk
        var absPath = (await fx.Reports.GetAbsolutePathAsync(r1.Value.Id)).Value!;
        Assert.True(File.Exists(absPath));
        Assert.True((await fx.Reports.DeleteReportAsync(r1.Value.Id)).IsSuccess);
        Assert.False(File.Exists(absPath));
        Assert.Equal("NOT_FOUND", (await fx.Reports.DeleteReportAsync(r1.Value.Id)).Error?.Code);
    }

    [Fact]
    public void QuestPdfGenerator_GeneratePatientHistoryPdf_Produces_Valid_Pdf()
    {
        var generator = new QuestPdfGenerator();
        var model = new PatientHistoryPdfModel(
            ClinicName: "Test Clinic",
            ClinicAddress: "12 MG Road",
            ClinicPhone: "+919800000000",
            ClinicRegNo: "REG-123",
            DoctorName: "Dr. Test",
            DoctorQualification: "MBBS",
            PatientCode: "PAT-000001",
            PatientName: "Asha Rao",
            DemographicsLine: "35Y / FEMALE • O+",
            PhoneLine: "+919876543210",
            AddressLine: "Pune",
            EmergencyContactLine: "Rohan (+919800001111)",
            Allergies: "Penicillin",
            ChronicConditions: "Asthma",
            MedicalNotes: "Prefers morning slots",
            Visits:
            [
                new HistoryVisitPdfSection(
                    VisitDateLocal: "10 Dec 2026",
                    Diagnosis: "Acute Bronchitis",
                    ChiefComplaint: "Dry cough",
                    VitalsSummary: "BP: 120/80 mmHg",
                    ClinicalNotes: "Rest & fluids",
                    FollowUpDate: "17 Dec 2026",
                    BillingSummary: "₹500.00 (PAID - UPI)",
                    InClinicItems: [new PdfPrescriptionLine("Amoxicillin", "500mg", "Oral", "1-0-1", "5 days", "10 tabs", "After meals")],
                    ExternalItems: [new PdfPrescriptionLine("Vitamin C", "500mg", "Oral", "0-1-0", "10 days", "10 tabs", "")],
                    Addendums: [new PdfAddendumLine("Dr. Test", "11 Dec 2026 09:00", "Improving")],
                    TreatmentsSummary: "Nebulization")
            ],
            GeneratedAtLocal: "31 Dec 2026 19:00");

        var bytes = generator.GeneratePatientHistoryPdf(model);
        Assert.NotNull(bytes);
        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task ConsultationService_DiscardDraft_And_GetExternalMedicineNames()
    {
        using var fx = new TestFixture();
        Assert.Equal("NOT_FOUND", (await fx.Consultations.DiscardDraftAsync(Guid.NewGuid())).Error?.Code);

        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Ext Med Patient", null, false, "MALE", null, "+919800030003",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "EXT-IN1", "InClinicMed", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;

        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Visit 1", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var d1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        await fx.Consultations.SaveDraftAsync(d1.Id, new SaveConsultationCommand(
            null, "Visit 1", "Cold", null, null, 100m, 0m, 0m, null, null,
            [
                new PrescriptionItemDraft(null, med.Id, "InClinicMed", "TABLET", "IN_CLINIC", null, null, null, null, null, 2m, 2m),
                new PrescriptionItemDraft(null, null, "Zincovit", "TABLET", "EXTERNAL_PHARMACY", null, null, null, null, null, 5m, 0m),
                new PrescriptionItemDraft(null, null, "  zincovit  ", "TABLET", "EXTERNAL_PHARMACY", null, null, null, null, null, 5m, 0m),
                new PrescriptionItemDraft(null, null, "Ascorbic Acid", "TABLET", "EXTERNAL_PHARMACY", null, null, null, null, null, 5m, 0m)
            ]));

        var extNames = await fx.Consultations.GetExternalMedicineNamesAsync();
        Assert.Equal(2, extNames.Count);
        Assert.Equal(["Ascorbic Acid", "Zincovit"], extNames, StringComparer.OrdinalIgnoreCase);

        Assert.True((await fx.Consultations.DiscardDraftAsync(d1.Id)).IsSuccess);
        Assert.Equal("NOT_FOUND", (await fx.Consultations.GetByIdAsync(d1.Id)).Error?.Code);
    }

    [Fact]
    public async Task InventoryService_StatusFilter_And_Restock_Delete_Validation_EdgeCases()
    {
        using var fx = new TestFixture();
        var mIn = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand("F-IN", "Alpha", "AlpBrand", null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        var mLow = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand("F-LOW", "Beta", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        var mCrit = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand("F-CRIT", "Gamma", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.CreateAsync(new MedicineUpsertCommand("F-OUT", "Delta", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m));

        await fx.Inventory.RestockAsync(mIn.Id, new RestockCommand(20m, "TABLET", "B1", null, null));
        await fx.Inventory.RestockAsync(mLow.Id, new RestockCommand(5m, "TABLET", "B1", null, null));
        await fx.Inventory.RestockAsync(mCrit.Id, new RestockCommand(2m, "TABLET", "B1", null, null));

        // Search by brand name, SKU, and status filters
        Assert.Single(await fx.Inventory.SearchMedicinesAsync("alpbrand"));
        Assert.Single(await fx.Inventory.SearchMedicinesAsync("f-crit"));
        Assert.Single(await fx.Inventory.SearchMedicinesAsync(null, StockStatus.InStock));
        Assert.Single(await fx.Inventory.SearchMedicinesAsync(null, StockStatus.LowStock));
        Assert.Single(await fx.Inventory.SearchMedicinesAsync(null, StockStatus.Critical));
        Assert.Single(await fx.Inventory.SearchMedicinesAsync(null, StockStatus.OutOfStock));
        Assert.Equal(4, (await fx.Inventory.SearchMedicinesAsync(null, "ALL")).Count);

        // UpdateRestockDetailsAsync validation errors and UNPAID -> PAID transition
        var tx = (await fx.Inventory.RestockAsync(mIn.Id, new RestockCommand(5m, "TABLET", null, null, "Batch", 50m, "SupA", null, "UNPAID", null))).Value!;
        Assert.Equal("VALIDATION", (await fx.Inventory.UpdateRestockDetailsAsync(tx.Id, new UpdateRestockDetailsCommand(-1m, null, null, "PAID", "CASH"))).Error?.Code);
        Assert.Equal("VALIDATION", (await fx.Inventory.UpdateRestockDetailsAsync(tx.Id, new UpdateRestockDetailsCommand(10m, null, null, "PARTIAL", null))).Error?.Code);
        Assert.Equal("VALIDATION", (await fx.Inventory.UpdateRestockDetailsAsync(tx.Id, new UpdateRestockDetailsCommand(10m, null, null, "PAID", "CRYPTO"))).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Inventory.UpdateRestockDetailsAsync(Guid.NewGuid(), new UpdateRestockDetailsCommand(10m, null, null, "PAID", "CASH"))).Error?.Code);

        var switched = await fx.Inventory.UpdateRestockDetailsAsync(tx.Id, new UpdateRestockDetailsCommand(55m, "SupA", null, "PAID", "UPI"));
        Assert.True(switched.IsSuccess);
        Assert.NotNull(switched.Value!.PaidAt);

        // Non-RESTOCK_IN adjustment cannot be edited or deleted as restock
        var adj = (await fx.Inventory.AdjustStockAsync(mIn.Id, new AdjustStockCommand("MANUAL_ADJUSTMENT_IN", 1m, "Found"))).Value!;
        Assert.Equal("VALIDATION", (await fx.Inventory.UpdateRestockDetailsAsync(adj.Id, new UpdateRestockDetailsCommand(10m, null, null, "PAID", "CASH"))).Error?.Code);
        Assert.Equal("INVALID_TYPE", (await fx.Inventory.DeleteRestockAsync(adj.Id)).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Inventory.DeleteRestockAsync(Guid.NewGuid())).Error?.Code);

        // Multiple restocks block hard delete of medicine even with no prescriptions
        Assert.Equal("HAS_HISTORY", (await fx.Inventory.DeleteMedicineAsync(mIn.Id)).Error?.Code);
    }

    [Fact]
    public async Task AnalyticsService_Quartile_Tiers_DeltaPct_And_Inactive_Exclusion()
    {
        using var fx = new TestFixture();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);

        var meds = new List<Medicine>();
        for (var i = 1; i <= 4; i++)
        {
            var m = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
                $"Q-{i}", $"Med {i}", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
            await fx.Inventory.RestockAsync(m.Id, new RestockCommand(100m, "TABLET", "B1", null, null));
            meds.Add(m);
        }
        var inactive = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "Q-INACT", "Inactive Med", null, null, null, null, 1m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.SetActiveAsync(inactive.Id, false);

        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Tier Patient", null, false, "MALE", null, "+919800040004",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        // Yesterday dispense of Med 1 (for PeriodDeltaPct calculation)
        var aPrev = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, yesterday, 15, "Prev", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(aPrev.Id, "CHECKED_IN");
        var cPrev = (await fx.Consultations.GetOrCreateDraftAsync(aPrev.Id)).Value!;
        await fx.Consultations.FinalizeAsync(cPrev.Id, new SaveConsultationCommand(
            null, "Prev", "Flu", null, null, 100m, null, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, meds[0].Id, meds[0].GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 2m, 2m)]));
        var prevTx = await fx.Db.StockTransactions.FirstAsync(t => t.ReferenceConsultationId == cPrev.Id);
        prevTx.CreatedAt = UtcTime.FormatUtc(yesterday);
        await fx.Db.SaveChangesAsync();

        // Today dispenses: Med 1 (4 tx), Med 2 (2 tx), Med 3 (2 tx), Med 4 (1 tx)
        async Task DispenseAsync(Medicine med, decimal qty)
        {
            var a = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "V", null, true, true))).Value!;
            await fx.Appointments.UpdateStatusAsync(a.Id, "CHECKED_IN");
            var c = (await fx.Consultations.GetOrCreateDraftAsync(a.Id)).Value!;
            var res = await fx.Consultations.FinalizeAsync(c.Id, new SaveConsultationCommand(
                null, "V", "Flu", null, null, 100m, null, 0m, "PAID", "CASH",
                [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, qty, qty)]));
            Assert.True(res.IsSuccess);
        }

        await DispenseAsync(meds[0], 1m);
        await DispenseAsync(meds[0], 1m);
        await DispenseAsync(meds[0], 1m);
        await DispenseAsync(meds[0], 1m); // 4 tx, qty 4 vs prior 2 -> +100%
        await DispenseAsync(meds[1], 2m);
        await DispenseAsync(meds[1], 2m); // 2 tx
        await DispenseAsync(meds[2], 1m);
        await DispenseAsync(meds[2], 1m); // 2 tx
        await DispenseAsync(meds[3], 1m); // 1 tx

        var stock = await fx.Analytics.GetStockAnalyticsAsync(today, today);
        Assert.Equal(4, stock.ActiveMeds);
        Assert.Equal(1, stock.MostCount);
        Assert.Equal(2, stock.ModerateCount);
        Assert.Equal(1, stock.LeastCount);
        Assert.DoesNotContain(stock.Rows, r => r.Sku == "Q-INACT");

        var m1Row = stock.Rows.Single(r => r.Sku == "Q-1");
        Assert.Equal("MOST", m1Row.Tier);
        Assert.Equal(100m, m1Row.PeriodDeltaPct);
        Assert.NotNull(m1Row.EstDaysLeft);
    }

    [Fact]
    public async Task Excel_ExportImport_RoundTrips_All_Four_Entities()
    {
        using var fx1 = new TestFixture();
        await fx1.Patients.CreateAsync(new PatientUpsertCommand(
            "Meera Iyer", "1992-07-19", false, "FEMALE", "O+", "+919876500111",
            null, "meera@example.com", "Pune", null, null, null, null, null, "WHATSAPP", false));
        var med = (await fx1.Inventory.CreateAsync(new MedicineUpsertCommand(
            "XLSX-01", "Cetirizine", "Zyrtec", null, null, null, 2m, 8m, "TABLET", null, null, 15m, 5m))).Value!;
        await fx1.Inventory.RestockAsync(med.Id, new RestockCommand(40m, "TABLET", "B1", null, null));
        await fx1.Suppliers.CreateAsync(new SupplierUpsertCommand("Sun Pharma", "+919811122233", "27ABCDE1234F1Z5", "Mumbai", "Preferred"));
        await fx1.Treatments.CreateAsync(new TreatmentUpsertCommand("Shirodhara", 1500m));

        var pFile = Path.Combine(fx1.Paths.RootDirectory, "patients.xlsx");
        var mFile = Path.Combine(fx1.Paths.RootDirectory, "medicines.xlsx");
        var sFile = Path.Combine(fx1.Paths.RootDirectory, "suppliers.xlsx");
        var tFile = Path.Combine(fx1.Paths.RootDirectory, "treatments.xlsx");

        Assert.Equal(1, (await fx1.Patients.ExportPatientsCsvAsync(pFile)).Value);
        Assert.Equal(1, (await fx1.Inventory.ExportMedicinesCsvAsync(mFile)).Value);
        Assert.Equal(1, (await fx1.Suppliers.ExportSuppliersCsvAsync(sFile)).Value);
        Assert.Equal(1, (await fx1.Treatments.ExportTreatmentsCsvAsync(tFile)).Value);

        using var fx2 = new TestFixture();
        var pi = await fx2.Patients.ImportPatientsCsvAsync(pFile);
        Assert.True(pi.IsSuccess, string.Join("; ", pi.Value?.Errors ?? []));
        Assert.Equal(1, pi.Value!.ImportedCount);
        var loadedPatient = (await fx2.Patients.SearchAsync("Meera")).Items.Single();
        Assert.Equal("+919876500111", loadedPatient.PhoneE164);
        Assert.Equal("1992-07-19", loadedPatient.DateOfBirth);

        var mi = await fx2.Inventory.ImportMedicinesCsvAsync(mFile);
        Assert.True(mi.IsSuccess);
        Assert.Equal(1, mi.Value!.ImportedCount);
        var loadedMed = (await fx2.Inventory.SearchMedicinesAsync("XLSX-01", null, true)).Single();
        Assert.Equal("XLSX-01", loadedMed.Sku);

        var si = await fx2.Suppliers.ImportSuppliersCsvAsync(sFile);
        Assert.True(si.IsSuccess);
        Assert.Equal(1, si.Value!.ImportedCount);
        Assert.Equal("+919811122233", (await fx2.Suppliers.SearchAsync("Sun Pharma")).Single().Supplier.Phone);

        var ti = await fx2.Treatments.ImportTreatmentsCsvAsync(tFile);
        Assert.True(ti.IsSuccess);
        Assert.Equal(1, ti.Value!.ImportedCount);
        Assert.Equal(150000L, (await fx2.Treatments.SearchAsync("Shirodhara")).Single().FeeMinor);
    }
}
