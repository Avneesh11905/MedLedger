using System.Security.Cryptography;
using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Services;

public sealed class ReportPdfService(
    MedLedgerDbContext db,
    ISettingsService settings,
    IPdfGenerator pdfGenerator,
    IAppPaths paths,
    IOutboxService outbox,
    ILogger<ReportPdfService>? logger = null) : IReportPdfService
{
    private sealed record TreatmentLine(string Name, decimal Fee);
    private async Task<Result<(Consultation Consultation, ConsultationPdfModel Model)>> BuildConsultationModelAsync(Guid consultationId, string paperSize, Func<Task<string>> reportCodeProvider, CancellationToken ct)
    {
        var c = await db.Consultations.AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.PrescriptionItems)
            .Include(x => x.Addendums)
            .FirstOrDefaultAsync(x => x.Id == consultationId, ct);
        if (c is null) return Result<(Consultation, ConsultationPdfModel)>.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "FINALIZED") return Result<(Consultation, ConsultationPdfModel)>.Failure("INVALID_STATUS", "Cannot generate PDF for a DRAFT consultation.");

        var cfg = await settings.GetAllAsync(ct);
        var inClinic = new List<PdfPrescriptionLine>();
        var external = new List<PdfPrescriptionLine>();

        foreach (var it in c.PrescriptionItems)
        {
            if (it.DispensingSource == "EXTERNAL_PHARMACY" || it.QuantityDispensedMilli == 0)
            {
                external.Add(new PdfPrescriptionLine(
                    it.MedicineNameSnapshot, it.Dosage ?? "", it.Route ?? "", it.Frequency ?? "",
                    it.Duration ?? "", ScaledMath.FormatQuantity(it.QuantityPrescribedMilli, it.UnitSnapshot), it.Instructions ?? ""));
            }
            else if (it.QuantityDispensedMilli < it.QuantityPrescribedMilli)
            {
                inClinic.Add(new PdfPrescriptionLine(
                    it.MedicineNameSnapshot, it.Dosage ?? "", it.Route ?? "", it.Frequency ?? "",
                    it.Duration ?? "", ScaledMath.FormatQuantity(it.QuantityDispensedMilli, it.UnitSnapshot), it.Instructions ?? ""));
                external.Add(new PdfPrescriptionLine(
                    it.MedicineNameSnapshot, it.Dosage ?? "", it.Route ?? "", it.Frequency ?? "",
                    it.Duration ?? "", ScaledMath.FormatQuantity(it.QuantityPrescribedMilli - it.QuantityDispensedMilli, it.UnitSnapshot), it.Instructions ?? ""));
            }
            else
            {
                inClinic.Add(new PdfPrescriptionLine(
                    it.MedicineNameSnapshot, it.Dosage ?? "", it.Route ?? "", it.Frequency ?? "",
                    it.Duration ?? "", ScaledMath.FormatQuantity(it.QuantityDispensedMilli, it.UnitSnapshot), it.Instructions ?? ""));
            }
        }

        var reportCode = await reportCodeProvider();
        var nowLocal = DateTime.Now;
        var visitLocal = c.FinalizedAt is not null ? TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(c.FinalizedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy") : nowLocal.ToString("dd MMM yyyy");
        var logoAbs = paths.ResolveExistingPath(cfg.GetValueOrDefault(SettingsKeys.ClinicLogoPath, ""));

        var ageText = "—";
        if (c.Patient?.DateOfBirth is not null && DateOnly.TryParse(c.Patient.DateOfBirth, out var dob))
        {
            var age = DateTime.Now.Year - dob.Year;
            ageText = $"{(c.Patient.IsDobEstimated ? "~" : "")}{age}Y / {c.Patient.Sex}";
        }
        else if (c.Patient is not null) ageText = c.Patient.Sex;

        string? GetOpt(string key) => cfg.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : null;

        var cur = c.CurrencyCode ?? "INR";
        var combinedConsult = c.ConsultationFeeMinor ?? 0;
        long treatmentTotal = 0;
        var treatmentLabel = "";
        if (!string.IsNullOrWhiteSpace(c.TreatmentsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<TreatmentLine>>(c.TreatmentsJson);
                if (parsed is { Count: > 0 })
                {
                    treatmentTotal = parsed.Sum(t => ScaledMath.ToMinorUnits(t.Fee));
                    treatmentLabel = string.Join(", ", parsed.Select(t => $"{t.Name} ({ScaledMath.FormatMoney(ScaledMath.ToMinorUnits(t.Fee), cur)})"));
                }
            }
            catch (JsonException ex)
            {
                logger?.LogWarning(ex, "Failed to parse treatments_json for consultation {ConsultationId}", consultationId);
            }
        }
        var baseConsult = Math.Max(0, combinedConsult - treatmentTotal);
        var medCharge = c.MedicineChargeMinor ?? 0;
        var discount = c.DiscountAmountMinor;
        var net = combinedConsult + medCharge - discount;
        var billingText = treatmentTotal > 0
            ? $"Consult Fee: {ScaledMath.FormatMoney(baseConsult, cur)}  |  Treatments: {treatmentLabel}  |  Medicines: {ScaledMath.FormatMoney(medCharge, cur)}  |  Discount: {ScaledMath.FormatMoney(discount, cur)}  |  Total: {ScaledMath.FormatMoney(net, cur)}  ({c.PaymentStatus}{(string.IsNullOrWhiteSpace(c.PaymentMode) ? "" : " via " + c.PaymentMode)})"
            : $"Consult Fee: {ScaledMath.FormatMoney(baseConsult, cur)}  |  Medicines: {ScaledMath.FormatMoney(medCharge, cur)}  |  Discount: {ScaledMath.FormatMoney(discount, cur)}  |  Total: {ScaledMath.FormatMoney(net, cur)}  ({c.PaymentStatus}{(string.IsNullOrWhiteSpace(c.PaymentMode) ? "" : " via " + c.PaymentMode)})";

        var model = new ConsultationPdfModel(
            reportCode,
            paperSize.ToUpperInvariant() == "A5" ? "A5" : "A4",
            cfg.GetValueOrDefault(SettingsKeys.ClinicName, "MedLedger Clinic"),
            GetOpt(SettingsKeys.ClinicAddress),
            GetOpt(SettingsKeys.ClinicPhone),
            GetOpt(SettingsKeys.ClinicRegNo),
            logoAbs,
            cfg.GetValueOrDefault(SettingsKeys.DoctorName, "Doctor"),
            GetOpt(SettingsKeys.DoctorQualification),
            GetOpt(SettingsKeys.DoctorRegNo),
            GetOpt(SettingsKeys.DoctorPhone),
            c.Patient?.PatientCode ?? "",
            c.Patient?.FullName ?? "",
            ageText,
            visitLocal,
            c.VitalsJson,
            c.ChiefComplaint,
            c.DiagnosisSummary,
            c.ClinicalNotes,
            c.FollowUpDate,
            inClinic,
            external,
            c.Addendums.OrderBy(a => a.CreatedAt).Select(a => new PdfAddendumLine(a.AuthorName, TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy HH:mm"), a.NoteText)).ToList(),
            nowLocal.ToString("dd MMM yyyy HH:mm"),
            billingText);

        return Result<(Consultation, ConsultationPdfModel)>.Success((c, model));
    }

    public async Task<Result<IReadOnlyList<byte[]>>> PreviewReportAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default)
    {
        var built = await BuildConsultationModelAsync(consultationId, paperSize, () => Task.FromResult("PREVIEW"), ct);
        if (!built.IsSuccess) return Result<IReadOnlyList<byte[]>>.Failure(built.Error!.Code, built.Error.Message);
        return Result<IReadOnlyList<byte[]>>.Success(pdfGenerator.RenderConsultationPreviewPages(built.Value!.Model));
    }

    public async Task<Result<ClinicalReport>> GeneratePdfAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var built = await BuildConsultationModelAsync(consultationId, paperSize, () => CounterHelper.NextReportCodeAsync(db, ct), ct);
        if (!built.IsSuccess) return Result<ClinicalReport>.Failure(built.Error!.Code, built.Error.Message);

        var (c, model) = built.Value!;
        var nowLocal = DateTime.Now;
        var pdfBytes = pdfGenerator.GenerateConsultationPdf(model);
        var relPath = $"reports/{nowLocal:yyyy}/{nowLocal:MM}/{model.ReportCode}.pdf";
        var absPath = paths.ResolveRelative(relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(absPath)!);
        await File.WriteAllBytesAsync(absPath, pdfBytes, ct);

        var hash = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));
        var report = new ClinicalReport
        {
            Id = Guid.NewGuid(),
            ReportCode = model.ReportCode,
            ConsultationId = c.Id,
            ReportSnapshotJson = JsonSerializer.Serialize(new { model.ReportCode, model.DiagnosisSummary, inClinic = model.InClinicItems.Count, external = model.ExternalItems.Count }),
            LocalFilePath = relPath,
            PaperSize = model.PaperSize,
            Sha256Hash = hash,
            GeneratedAt = UtcTime.NowUtc()
        };
        db.ClinicalReports.Add(report);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<ClinicalReport>.Success(report);
    }

    private async Task<Result<InvoicePdfModel>> BuildInvoiceModelAsync(Guid consultationId, string paperSize, Func<Task<string>> invoiceCodeProvider, CancellationToken ct)
    {
        var c = await db.Consultations.AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.PrescriptionItems)
            .FirstOrDefaultAsync(x => x.Id == consultationId, ct);
        if (c is null) return Result<InvoicePdfModel>.Failure("NOT_FOUND", "Consultation not found.");
        if (c.Status != "FINALIZED") return Result<InvoicePdfModel>.Failure("INVALID_STATUS", "Cannot generate an invoice for a DRAFT consultation.");

        var cfg = await settings.GetAllAsync(ct);
        string? GetOpt(string key) => cfg.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : null;

        var cur = c.CurrencyCode ?? DomainConstants.DefaultCurrency;
        var lines = new List<PdfInvoiceLine>();

        var combinedConsult = c.ConsultationFeeMinor ?? 0;
        var parsedTreatments = new List<TreatmentLine>();
        if (!string.IsNullOrWhiteSpace(c.TreatmentsJson))
        {
            try
            {
                parsedTreatments = JsonSerializer.Deserialize<List<TreatmentLine>>(c.TreatmentsJson) ?? [];
            }
            catch (JsonException ex)
            {
                logger?.LogWarning(ex, "Failed to parse treatments_json for consultation {ConsultationId}", consultationId);
            }
        }
        var treatmentTotal = parsedTreatments.Sum(t => ScaledMath.ToMinorUnits(t.Fee));
        var baseConsult = Math.Max(0, combinedConsult - treatmentTotal);

        if (baseConsult > 0)
            lines.Add(new PdfInvoiceLine("Consultation Fee", "1", ScaledMath.FormatMoney(baseConsult, cur), ScaledMath.FormatMoney(baseConsult, cur)));

        foreach (var t in parsedTreatments)
        {
            var feeMinor = ScaledMath.ToMinorUnits(t.Fee);
            lines.Add(new PdfInvoiceLine(t.Name, "1", ScaledMath.FormatMoney(feeMinor, cur), ScaledMath.FormatMoney(feeMinor, cur)));
        }

        var medCharge = c.MedicineChargeMinor ?? 0;
        var dispensedPriced = c.PrescriptionItems
            .Where(i => i.DispensingSource == "IN_CLINIC" && i.QuantityDispensedMilli > 0 && i.UnitPriceSnapshotMinor.HasValue)
            .ToList();
        var itemizedMedTotal = dispensedPriced.Sum(i => ScaledMath.ComputeLineChargeMinor(i.QuantityDispensedMilli, i.UnitPriceSnapshotMinor!.Value));

        if (dispensedPriced.Count > 0 && itemizedMedTotal == medCharge)
        {
            foreach (var it in dispensedPriced)
            {
                var lineMinor = ScaledMath.ComputeLineChargeMinor(it.QuantityDispensedMilli, it.UnitPriceSnapshotMinor!.Value);
                lines.Add(new PdfInvoiceLine(
                    it.MedicineNameSnapshot,
                    ScaledMath.FormatQuantity(it.QuantityDispensedMilli, it.UnitSnapshot),
                    ScaledMath.FormatMoney(it.UnitPriceSnapshotMinor.Value, cur),
                    ScaledMath.FormatMoney(lineMinor, cur)));
            }
        }
        else if (medCharge > 0)
        {
            lines.Add(new PdfInvoiceLine("Medicines & Dispensing", "1", ScaledMath.FormatMoney(medCharge, cur), ScaledMath.FormatMoney(medCharge, cur)));
        }

        if (lines.Count == 0)
            lines.Add(new PdfInvoiceLine("Consultation", "1", ScaledMath.FormatMoney(0, cur), ScaledMath.FormatMoney(0, cur)));

        var subtotal = combinedConsult + medCharge;
        var discount = c.DiscountAmountMinor;
        var total = Math.Max(0, subtotal - discount);

        var invoiceCode = await invoiceCodeProvider();

        var nowLocal = DateTime.Now;
        var visitLocal = c.FinalizedAt is not null
            ? TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(c.FinalizedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy")
            : nowLocal.ToString("dd MMM yyyy");
        var paidAtLocal = !string.IsNullOrWhiteSpace(c.PaidAt)
            ? TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(c.PaidAt), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt")
            : null;
        var logoAbs = paths.ResolveExistingPath(cfg.GetValueOrDefault(SettingsKeys.ClinicLogoPath, ""));

        var model = new InvoicePdfModel(
            invoiceCode,
            paperSize.ToUpperInvariant() == "A5" ? "A5" : "A4",
            cfg.GetValueOrDefault(SettingsKeys.ClinicName, "MedLedger Clinic"),
            GetOpt(SettingsKeys.ClinicAddress),
            GetOpt(SettingsKeys.ClinicPhone),
            GetOpt(SettingsKeys.ClinicRegNo),
            logoAbs,
            cfg.GetValueOrDefault(SettingsKeys.DoctorName, "Doctor"),
            GetOpt(SettingsKeys.DoctorQualification),
            GetOpt(SettingsKeys.DoctorRegNo),
            c.Patient?.PatientCode ?? "",
            c.Patient?.FullName ?? "",
            c.Patient?.PhoneE164,
            visitLocal,
            cur,
            lines,
            ScaledMath.FormatMoney(subtotal, cur),
            ScaledMath.FormatMoney(discount, cur),
            ScaledMath.FormatMoney(total, cur),
            c.PaymentStatus,
            c.PaymentMode,
            paidAtLocal,
            nowLocal.ToString("dd MMM yyyy HH:mm"));

        return Result<InvoicePdfModel>.Success(model);
    }

    public async Task<Result<IReadOnlyList<byte[]>>> PreviewInvoiceAsync(Guid consultationId, string paperSize = "A4", CancellationToken ct = default)
    {
        var built = await BuildInvoiceModelAsync(consultationId, paperSize, () => Task.FromResult("PREVIEW"), ct);
        if (!built.IsSuccess) return Result<IReadOnlyList<byte[]>>.Failure(built.Error!.Code, built.Error.Message);
        return Result<IReadOnlyList<byte[]>>.Success(pdfGenerator.RenderInvoicePreviewPages(built.Value!));
    }

    public async Task<Result<string>> GenerateInvoicePdfAsync(Guid consultationId, string paperSize = "A4", string? destPath = null, CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var built = await BuildInvoiceModelAsync(consultationId, paperSize, () => CounterHelper.NextInvoiceCodeAsync(db, ct), ct);
        if (!built.IsSuccess) return Result<string>.Failure(built.Error!.Code, built.Error.Message);
        await tx.CommitAsync(ct);

        var model = built.Value!;
        var nowLocal = DateTime.Now;
        var pdfBytes = pdfGenerator.GenerateInvoicePdf(model);
        var targetPath = !string.IsNullOrWhiteSpace(destPath)
            ? destPath
            : paths.ResolveRelative($"reports/{nowLocal:yyyy}/{nowLocal:MM}/{model.InvoiceNumber}.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        await File.WriteAllBytesAsync(targetPath, pdfBytes, ct);
        return Result<string>.Success(targetPath);
    }

    public async Task<IReadOnlyList<ClinicalReport>> GetByConsultationAsync(Guid consultationId, CancellationToken ct = default)
        => await db.ClinicalReports.AsNoTracking().Where(r => r.ConsultationId == consultationId).OrderByDescending(r => r.GeneratedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<ClinicalReport>> GetByPatientAsync(Guid patientId, CancellationToken ct = default)
        => await db.ClinicalReports.AsNoTracking().Include(r => r.Consultation).Where(r => r.Consultation!.PatientId == patientId).OrderByDescending(r => r.GeneratedAt).ToListAsync(ct);

    public async Task<Result<string>> GetAbsolutePathAsync(Guid reportId, CancellationToken ct = default)
    {
        var r = await db.ClinicalReports.AsNoTracking().FirstOrDefaultAsync(x => x.Id == reportId, ct);
        if (r is null) return Result<string>.Failure("NOT_FOUND", "Report not found.");
        var abs = paths.ResolveRelative(r.LocalFilePath);
        return File.Exists(abs) ? Result<string>.Success(abs) : Result<string>.Failure("FILE_MISSING", "PDF file is missing on disk.");
    }

    public async Task<Result<NotificationOutbox>> EmailPdfAsync(Guid reportId, string toEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail)) return Result<NotificationOutbox>.Failure("VALIDATION", "Recipient email is required.");
        var mode = (await settings.GetAsync(SettingsKeys.EmailProviderMode, "SMTP", ct)).ToUpperInvariant();
        if (mode == "DISABLED") return Result<NotificationOutbox>.Failure("EMAIL_DISABLED", "Email provider is disabled in Settings.");

        var r = await db.ClinicalReports.AsNoTracking().Include(x => x.Consultation).ThenInclude(c => c!.Patient).FirstOrDefaultAsync(x => x.Id == reportId, ct);
        if (r is null) return Result<NotificationOutbox>.Failure("NOT_FOUND", "Report not found.");

        var clinic = await settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic", ct);
        var now = UtcTime.NowUtc();
        var row = new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"report-pdf:{r.Id}:{toEmail.Trim().ToLowerInvariant()}:{Guid.NewGuid():N}",
            Channel = "EMAIL",
            ProviderMode = mode,
            RecipientType = "PATIENT",
            RecipientAddress = toEmail.Trim(),
            TemplateCode = "REPORT_PDF",
            PayloadJson = JsonSerializer.Serialize(new
            {
                subject = $"{clinic} — Consultation Report ({r.ReportCode})",
                htmlBody = $"<p>Dear {r.Consultation?.Patient?.FullName ?? "Patient"},</p><p>Please find your consultation summary ({r.ReportCode}) attached.</p><p>— {clinic}</p>",
                attachmentName = $"{r.ReportCode}.pdf"
            }),
            AttachmentLocalPath = r.LocalFilePath,
            Status = "PENDING",
            CreatedAt = now,
            UpdatedAt = now
        };
        db.NotificationOutbox.Add(row);
        await db.SaveChangesAsync(ct);
        await outbox.ProcessPendingAsync(ct);
        return Result<NotificationOutbox>.Success(row);
    }
}
