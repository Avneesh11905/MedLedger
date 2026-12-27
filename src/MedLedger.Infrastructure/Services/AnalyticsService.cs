using System.Text;
using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class AnalyticsService(
    MedLedgerDbContext db,
    ISettingsService settings,
    IPdfGenerator pdfGenerator,
    IAppPaths paths,
    IOutboxService outbox) : IAnalyticsService
{
    public async Task<IReadOnlyList<string>> GetClinicInsightsAsync(DateOnly startDate, DateOnly endDate, string? currencyCode = null, CancellationToken ct = default)
    {
        var stock = await GetStockAnalyticsAsync(startDate, endDate, ct);
        var pts = await GetPatientAnalyticsAsync(startDate, endDate, ct);
        var earn = await GetEarningsAnalyticsAsync(startDate, endDate, currencyCode, ct);

        var insights = new List<string>();
        var topMover = stock.Rows.FirstOrDefault(r => r.DispenseTx > 0);
        if (topMover is not null)
        {
            var delta = topMover.PeriodDeltaPct.HasValue ? $"{(topMover.PeriodDeltaPct >= 0 ? "+" : "")}{topMover.PeriodDeltaPct:0.#}% vs prior" : "new activity";
            var days = topMover.EstDaysLeft.HasValue ? $", ~{topMover.EstDaysLeft} days left" : "";
            insights.Add($"Top mover: {topMover.Name} ({delta}{days}).");
        }
        if (stock.DormantCount > 0)
            insights.Add($"{stock.DormantCount} dormant medicine(s) had 0 dispenses — review shelf stock.");
        var peakDay = pts.PeakDays.FirstOrDefault();
        if (peakDay is not null)
            insights.Add($"Peak clinic day: {peakDay.Label} ({peakDay.Count} finalized visits).");
        var topMode = earn.PaymentModeMix.FirstOrDefault();
        if (topMode is not null && earn.PaidVisits > 0)
            insights.Add($"Top payment mode: {topMode.Label} ({topMode.Count} paid visits).");

        if (insights.Count == 0)
            insights.Add("Record consultations and stock movements to see automated insights.");
        return insights;
    }

    public async Task<StockAnalyticsDto> GetStockAnalyticsAsync(DateOnly startDate, DateOnly endDate, CancellationToken ct = default)
    {
        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(startDate, endDate);
        var rangeDays = Math.Max(1, endDate.DayNumber - startDate.DayNumber + 1);

        var (prevStart, prevEnd) = startDate.Day == 1 && endDate == new DateOnly(startDate.Year, startDate.Month, DateTime.DaysInMonth(startDate.Year, startDate.Month))
            ? (startDate.AddMonths(-1), startDate.AddDays(-1))
            : (startDate.AddDays(-rangeDays), startDate.AddDays(-1));
        var (prevStartUtc, prevEndUtc) = UtcTime.LocalDateRangeToUtc(prevStart, prevEnd);

        var meds = await db.Medicines.AsNoTracking().ToListAsync(ct);
        var txs = await db.StockTransactions.AsNoTracking()
            .Where(t => string.Compare(t.CreatedAt, prevStartUtc) >= 0 && string.Compare(t.CreatedAt, endUtc) < 0)
            .ToListAsync(ct);

        var currTxs = txs.Where(t => string.Compare(t.CreatedAt, startUtc) >= 0).ToList();
        var prevTxs = txs.Where(t => string.Compare(t.CreatedAt, prevEndUtc) < 0).ToList();

        var activeMeds = meds.Count(m => m.IsActive);
        var lowCritOut = meds.Count(m => m.IsActive && m.CurrentQuantityMilli <= m.LowThresholdMilli);
        var dispenseTxCount = currTxs.Count(t => t.TxType == "DISPENSED_OUT");
        var restockTxCount = currTxs.Count(t => t.TxType == "RESTOCK_IN");

        var rows = new List<(Medicine Med, int NetTx, long NetDispMilli, long PrevDispMilli)>();
        foreach (var m in meds)
        {
            var mCurr = currTxs.Where(t => t.MedicineId == m.Id).ToList();
            var mPrev = prevTxs.Where(t => t.MedicineId == m.Id).ToList();

            var dispCnt = mCurr.Count(t => t.TxType == "DISPENSED_OUT") - mCurr.Count(t => t.TxType == "RETURN_REVERSAL");
            var netTx = Math.Max(0, dispCnt);
            var netDisp = Math.Max(0, -mCurr.Where(t => t.TxType is "DISPENSED_OUT" or "RETURN_REVERSAL").Sum(t => t.QuantityDeltaMilli));
            var prevDisp = Math.Max(0, -mPrev.Where(t => t.TxType is "DISPENSED_OUT" or "RETURN_REVERSAL").Sum(t => t.QuantityDeltaMilli));

            if (!m.IsActive && netTx == 0 && netDisp == 0) continue;
            rows.Add((m, netTx, netDisp, prevDisp));
        }

        var moved = rows.Where(r => r.NetTx > 0).OrderByDescending(r => r.NetTx).ThenBy(r => r.Med.GenericName, StringComparer.OrdinalIgnoreCase).ToList();
        var dormant = rows.Where(r => r.NetTx == 0).OrderBy(r => r.Med.GenericName, StringComparer.OrdinalIgnoreCase).ToList();

        var tierMap = new Dictionary<Guid, string>();
        if (moved.Count == 1)
            tierMap[moved[0].Med.Id] = "MOST";
        else if (moved.Count is 2 or 3)
        {
            tierMap[moved[0].Med.Id] = "MOST";
            tierMap[moved[^1].Med.Id] = "LEAST";
            for (var i = 1; i < moved.Count - 1; i++) tierMap[moved[i].Med.Id] = "MODERATE";
        }
        else if (moved.Count >= 4)
        {
            var q = (int)Math.Floor(moved.Count * 0.25);
            for (var i = 0; i < moved.Count; i++)
                tierMap[moved[i].Med.Id] = i < q ? "MOST" : i >= moved.Count - q ? "LEAST" : "MODERATE";
        }

        var resultRows = moved.Concat(dormant).Select(r =>
        {
            var tier = tierMap.GetValueOrDefault(r.Med.Id, "DORMANT");
            decimal? deltaPct = r.PrevDispMilli > 0
                ? Math.Round((r.NetDispMilli - r.PrevDispMilli) * 100m / r.PrevDispMilli, 1)
                : null;
            int? daysLeft = r.NetDispMilli > 0
                ? (int)Math.Round(r.Med.CurrentQuantityMilli / (r.NetDispMilli / (double)rangeDays), MidpointRounding.AwayFromZero)
                : null;
            return new StockTierRow(
                r.Med.Id, r.Med.Sku, r.Med.GenericName, r.Med.BaseUnit, tier, r.NetTx,
                ScaledMath.FromMilliUnits(r.NetDispMilli), deltaPct,
                ScaledMath.FromMilliUnits(r.Med.CurrentQuantityMilli), daysLeft);
        }).ToList();

        return new StockAnalyticsDto(
            activeMeds, dispenseTxCount, restockTxCount, lowCritOut, dormant.Count,
            resultRows.Count(r => r.Tier == "MOST"),
            resultRows.Count(r => r.Tier == "MODERATE"),
            resultRows.Count(r => r.Tier == "LEAST"),
            resultRows);
    }

    public async Task<PatientAnalyticsDto> GetPatientAnalyticsAsync(DateOnly startDate, DateOnly endDate, CancellationToken ct = default)
    {
        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(startDate, endDate);

        var appts = await db.Appointments.AsNoTracking()
            .Where(a => string.Compare(a.ScheduledStartUtc, startUtc) >= 0 && string.Compare(a.ScheduledStartUtc, endUtc) < 0)
            .ToListAsync(ct);

        var finalized = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.FinalizedAt != null
                     && string.Compare(c.FinalizedAt, startUtc) >= 0 && string.Compare(c.FinalizedAt, endUtc) < 0)
            .ToListAsync(ct);

        var firstVisitByPatient = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.FinalizedAt != null)
            .GroupBy(c => c.PatientId)
            .Select(g => new { PatientId = g.Key, FirstAt = g.Min(x => x.FinalizedAt!) })
            .ToDictionaryAsync(x => x.PatientId, x => x.FirstAt, ct);

        var distinctPatients = finalized.Select(c => c.PatientId).Distinct().ToList();
        var newPts = distinctPatients.Count(pid => firstVisitByPatient.TryGetValue(pid, out var first) && string.Compare(first, startUtc) >= 0);
        var returningPts = distinctPatients.Count - newPts;

        decimal? cancelRate = appts.Count > 0
            ? Math.Round(appts.Count(a => a.Status is "CANCELLED" or "NO_SHOW") * 100m / appts.Count, 1)
            : null;

        var statuses = DomainConstants.ValidAppointmentStatuses
            .Select(s => new StatusCount(s, appts.Count(a => a.Status == s)))
            .ToList();

        var visitsPerDay = finalized
            .GroupBy(c => UtcTime.ToLocalDateString(UtcTime.ParseUtc(c.FinalizedAt!)))
            .OrderBy(g => g.Key)
            .Select(g => new NameCount(g.Key, g.Count()))
            .ToList();

        var topDx = finalized
            .Where(c => !string.IsNullOrWhiteSpace(c.DiagnosisSummary))
            .GroupBy(c => c.DiagnosisSummary!.Trim().ToLowerInvariant())
            .Select(g => new NameCount(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .Take(10)
            .ToList();

        var peakDays = finalized
            .GroupBy(c => TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(c.FinalizedAt!), TimeZoneInfo.Local).DayOfWeek.ToString())
            .Select(g => new NameCount(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        return new PatientAnalyticsDto(finalized.Count, newPts, returningPts, cancelRate, visitsPerDay, statuses, topDx, peakDays);
    }

    public async Task<EarningsAnalyticsDto> GetEarningsAnalyticsAsync(DateOnly startDate, DateOnly endDate, string? currencyCode = null, CancellationToken ct = default)
    {
        var currency = string.IsNullOrWhiteSpace(currencyCode)
            ? await settings.GetAsync(SettingsKeys.CurrencyCode, DomainConstants.DefaultCurrency, ct)
            : currencyCode.ToUpperInvariant();
        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(startDate, endDate);

        var paid = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.CurrencyCode == currency && c.PaymentStatus == "PAID" && c.PaidAt != null
                     && string.Compare(c.PaidAt, startUtc) >= 0 && string.Compare(c.PaidAt, endUtc) < 0)
            .ToListAsync(ct);

        var finalizedInRange = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.CurrencyCode == currency && c.FinalizedAt != null
                     && string.Compare(c.FinalizedAt, startUtc) >= 0 && string.Compare(c.FinalizedAt, endUtc) < 0)
            .ToListAsync(ct);

        long grossConsult = paid.Sum(c => c.ConsultationFeeMinor ?? 0);
        long grossMeds = paid.Sum(c => c.MedicineChargeMinor ?? 0);
        long discounts = paid.Sum(c => c.DiscountAmountMinor);
        long netTotal = grossConsult + grossMeds - discounts;

        var unpaidRows = finalizedInRange.Where(c => c.PaymentStatus == "UNPAID").ToList();
        long unpaidNet = unpaidRows.Sum(c => (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0) - c.DiscountAmountMinor);
        var waivedCount = finalizedInRange.Count(c => c.PaymentStatus == "WAIVED");

        var nonZeroPaid = paid.Where(c => ((c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0) - c.DiscountAmountMinor) > 0).ToList();
        decimal? avg = nonZeroPaid.Count > 0 ? Math.Round(ScaledMath.FromMinorUnits(netTotal) / nonZeroPaid.Count, 2) : null;

        var modeMix = nonZeroPaid
            .Where(c => !string.IsNullOrWhiteSpace(c.PaymentMode))
            .GroupBy(c => c.PaymentMode!)
            .Select(g => new NameCount(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        var trend = paid
            .GroupBy(c => UtcTime.ToLocalDateString(UtcTime.ParseUtc(c.PaidAt!)))
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, ScaledMath.FromMinorUnits(g.Sum(c => (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0) - c.DiscountAmountMinor))))
            .ToList();

        return new EarningsAnalyticsDto(
            currency,
            ScaledMath.FromMinorUnits(netTotal),
            ScaledMath.FromMinorUnits(grossConsult),
            ScaledMath.FromMinorUnits(grossMeds),
            ScaledMath.FromMinorUnits(discounts),
            ScaledMath.FromMinorUnits(unpaidNet),
            paid.Count,
            unpaidRows.Count,
            waivedCount,
            avg,
            modeMix,
            trend);
    }

    public async Task<Result<string>> ExportCsvAsync(string tab, DateOnly startDate, DateOnly endDate, string destPath, string? currencyCode = null, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        switch (tab.ToUpperInvariant())
        {
            case "STOCK":
                var s = await GetStockAnalyticsAsync(startDate, endDate, ct);
                sb.AppendLine("SKU,Name,Unit,Tier,DispenseTx,NetDispensed,DeltaPct,CurrentBalance,EstDaysLeft");
                foreach (var r in s.Rows)
                    sb.AppendLine($"{r.Sku},\"{r.Name}\",{r.Unit},{r.Tier},{r.DispenseTx},{r.NetDispensed},{r.PeriodDeltaPct?.ToString() ?? ""},{r.CurrentBalance},{r.EstDaysLeft?.ToString() ?? ""}");
                break;
            case "PATIENTS":
                var p = await GetPatientAnalyticsAsync(startDate, endDate, ct);
                sb.AppendLine("Metric,Value");
                sb.AppendLine($"TotalVisits,{p.TotalVisits}");
                sb.AppendLine($"NewPatients,{p.NewPatients}");
                sb.AppendLine($"ReturningPatients,{p.ReturningPatients}");
                sb.AppendLine($"CancelNoShowRatePct,{p.CancelNoShowRatePct?.ToString() ?? ""}");
                break;
            case "EARNINGS":
                var e = await GetEarningsAnalyticsAsync(startDate, endDate, currencyCode, ct);
                sb.AppendLine("Metric,Value");
                sb.AppendLine($"Currency,{e.CurrencyCode}");
                sb.AppendLine($"TotalRevenue,{e.TotalRevenue}");
                sb.AppendLine($"ConsultationFees,{e.ConsultationFees}");
                sb.AppendLine($"MedicineCharges,{e.MedicineCharges}");
                sb.AppendLine($"Discounts,{e.Discounts}");
                sb.AppendLine($"PendingUnpaid,{e.PendingUnpaid}");
                sb.AppendLine($"AvgRevenuePerVisit,{e.AvgRevenuePerVisit?.ToString() ?? ""}");
                break;
            default:
                return Result<string>.Failure("INVALID_TAB", "Tab must be STOCK, PATIENTS, or EARNINGS.");
        }
        await File.WriteAllTextAsync(destPath, sb.ToString(), ct);
        return Result<string>.Success(destPath);
    }

    public async Task<Result<string>> ExportPdfAsync(string tab, DateOnly startDate, DateOnly endDate, string destPath, string? currencyCode = null, CancellationToken ct = default)
    {
        var clinic = await settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic", ct);
        var logoRel = await settings.GetAsync(SettingsKeys.ClinicLogoPath, "", ct);
        string? logoAbs = !string.IsNullOrWhiteSpace(logoRel)
            ? (Path.IsPathRooted(logoRel) ? logoRel : paths.ResolveRelative(logoRel))
            : null;
        if (logoAbs is not null && !File.Exists(logoAbs)) logoAbs = null;

        var range = $"{startDate:yyyy-MM-dd} to {endDate:yyyy-MM-dd}";
        AnalyticsPdfModel model;
        switch (tab.ToUpperInvariant())
        {
            case "STOCK":
                var s = await GetStockAnalyticsAsync(startDate, endDate, ct);
                model = new AnalyticsPdfModel("Stock Analytics", range, clinic,
                    [("Active Meds", s.ActiveMeds.ToString()), ("Dispense Tx", s.DispenseTx.ToString()), ("Low/Crit/Out", s.LowCritOutCount.ToString()), ("Dormant", s.DormantCount.ToString())],
                    ["SKU", "Medicine", "Tier", "Dispensed", "Balance", "Days Left"],
                    s.Rows.Select(r => (IReadOnlyList<string>)[r.Sku, r.Name, r.Tier, $"{r.NetDispensed} {r.Unit}", $"{r.CurrentBalance} {r.Unit}", r.EstDaysLeft?.ToString() ?? "—"]).ToList(),
                    DateTime.Now.ToString("dd MMM yyyy HH:mm"),
                    logoAbs);
                break;
            case "PATIENTS":
                var p = await GetPatientAnalyticsAsync(startDate, endDate, ct);
                model = new AnalyticsPdfModel("Patient & Appointment Analytics", range, clinic,
                    [("Total Visits", p.TotalVisits.ToString()), ("New Patients", p.NewPatients.ToString()), ("Returning", p.ReturningPatients.ToString()), ("Cancel/No-Show", p.CancelNoShowRatePct.HasValue ? $"{p.CancelNoShowRatePct}%" : "—")],
                    ["Status", "Count"],
                    p.AppointmentStatuses.Select(x => (IReadOnlyList<string>)[x.Status, x.Count.ToString()]).ToList(),
                    DateTime.Now.ToString("dd MMM yyyy HH:mm"),
                    logoAbs);
                break;
            case "EARNINGS":
                var e = await GetEarningsAnalyticsAsync(startDate, endDate, currencyCode, ct);
                var sym = ScaledMath.CurrencySymbol(e.CurrencyCode);
                model = new AnalyticsPdfModel("Earnings Analytics", range, clinic,
                    [("Total Revenue", $"{sym}{e.TotalRevenue:N2}"), ("Consult Fees", $"{sym}{e.ConsultationFees:N2}"), ("Med Charges", $"{sym}{e.MedicineCharges:N2}"), ("Pending", $"{sym}{e.PendingUnpaid:N2}")],
                    ["Date", $"Collected ({e.CurrencyCode})"],
                    e.DailyTrend.Select(x => (IReadOnlyList<string>)[x.Date, $"{sym}{x.Amount:N2}"]).ToList(),
                    DateTime.Now.ToString("dd MMM yyyy HH:mm"),
                    logoAbs);
                break;
            default:
                return Result<string>.Failure("INVALID_TAB", "Tab must be STOCK, PATIENTS, or EARNINGS.");
        }
        await File.WriteAllBytesAsync(destPath, pdfGenerator.GenerateAnalyticsPdf(model), ct);
        return Result<string>.Success(destPath);
    }

    public async Task<Result<NotificationOutbox>> EmailSummaryAsync(string tab, DateOnly startDate, DateOnly endDate, string toEmail, string? currencyCode = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail)) return Result<NotificationOutbox>.Failure("VALIDATION", "Recipient email is required.");
        var mode = (await settings.GetAsync(SettingsKeys.EmailProviderMode, "SMTP", ct)).ToUpperInvariant();
        if (mode == "DISABLED") return Result<NotificationOutbox>.Failure("EMAIL_DISABLED", "Email provider is disabled in Settings.");

        var relTemp = $"reports/tmp-analytics-{tab.ToLowerInvariant()}-{Guid.NewGuid():N}.pdf";
        var absTemp = paths.ResolveRelative(relTemp);
        Directory.CreateDirectory(Path.GetDirectoryName(absTemp)!);
        var pdfRes = await ExportPdfAsync(tab, startDate, endDate, absTemp, currencyCode, ct);
        if (pdfRes.IsFailure) return Result<NotificationOutbox>.Failure(pdfRes.Error!.Code, pdfRes.Error.Message);

        var clinic = await settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic", ct);
        var now = UtcTime.NowUtc();
        var row = new NotificationOutbox
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = $"analytics-report:{tab.ToUpperInvariant()}:{startDate:yyyy-MM-dd}:{endDate:yyyy-MM-dd}:{toEmail.Trim().ToLowerInvariant()}:{Guid.NewGuid():N}",
            Channel = "EMAIL",
            ProviderMode = mode,
            RecipientType = "MANUAL_EXPORT",
            RecipientAddress = toEmail.Trim(),
            TemplateCode = "ANALYTICS_REPORT",
            PayloadJson = JsonSerializer.Serialize(new
            {
                subject = $"{clinic} — {tab.ToUpperInvariant()} Analytics ({startDate:yyyy-MM-dd} to {endDate:yyyy-MM-dd})",
                htmlBody = $"<p>Attached is the requested {tab.ToUpperInvariant()} analytics report for {startDate:yyyy-MM-dd} to {endDate:yyyy-MM-dd}.</p>",
                attachmentName = $"medledger-{tab.ToLowerInvariant()}-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf"
            }),
            AttachmentLocalPath = relTemp,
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
