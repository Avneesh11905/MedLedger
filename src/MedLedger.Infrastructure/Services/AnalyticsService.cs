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

        var stockPaidMinor = await db.StockTransactions.AsNoTracking()
            .Where(t => t.TxType == "RESTOCK_IN" && t.PaymentStatus == "PAID" && t.PaidAt != null && t.TotalCostMinor != null
                     && string.Compare(t.PaidAt, startUtc) >= 0 && string.Compare(t.PaidAt, endUtc) < 0)
            .SumAsync(t => t.TotalCostMinor!.Value, ct);

        var stockUnpaidMinor = await db.StockTransactions.AsNoTracking()
            .Where(t => t.TxType == "RESTOCK_IN" && t.PaymentStatus == "UNPAID" && t.TotalCostMinor != null
                     && string.Compare(t.CreatedAt, startUtc) >= 0 && string.Compare(t.CreatedAt, endUtc) < 0)
            .SumAsync(t => t.TotalCostMinor!.Value, ct);

        var netRevenue = ScaledMath.FromMinorUnits(netTotal);
        var stockSpendPaid = ScaledMath.FromMinorUnits(stockPaidMinor);
        var stockPayableUnpaid = ScaledMath.FromMinorUnits(stockUnpaidMinor);

        return new EarningsAnalyticsDto(
            currency,
            netRevenue,
            ScaledMath.FromMinorUnits(grossConsult),
            ScaledMath.FromMinorUnits(grossMeds),
            ScaledMath.FromMinorUnits(discounts),
            ScaledMath.FromMinorUnits(unpaidNet),
            paid.Count,
            unpaidRows.Count,
            waivedCount,
            avg,
            modeMix,
            trend,
            stockSpendPaid,
            stockPayableUnpaid,
            netRevenue - stockSpendPaid);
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
                sb.AppendLine($"StockSpendPaid,{e.StockSpendPaid}");
                sb.AppendLine($"StockPayableUnpaid,{e.StockPayableUnpaid}");
                sb.AppendLine($"NetCashFlow,{e.NetCashFlow}");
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
        var cfg = await settings.GetAllAsync(ct);
        string? GetOpt(string key) => cfg.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        var clinic = cfg.GetValueOrDefault(SettingsKeys.ClinicName, "MedLedger Clinic");
        var clinicAddress = GetOpt(SettingsKeys.ClinicAddress);
        var clinicPhone = GetOpt(SettingsKeys.ClinicPhone);
        var clinicRegNo = GetOpt(SettingsKeys.ClinicRegNo);
        var logoAbs = paths.ResolveExistingPath(GetOpt(SettingsKeys.ClinicLogoPath) ?? "");

        var daysCount = Math.Max(1, endDate.DayNumber - startDate.DayNumber + 1);
        var range = $"{startDate:dd MMM yyyy} – {endDate:dd MMM yyyy} ({daysCount} {(daysCount == 1 ? "day" : "days")})";
        var generated = DateTime.Now.ToString("dd MMM yyyy HH:mm");
        var insights = await GetClinicInsightsAsync(startDate, endDate, currencyCode, ct);

        static string FmtMoney(string sym, decimal amount)
            => amount < 0m ? $"-{sym}{Math.Abs(amount):N2}" : $"{sym}{amount:N2}";

        static string FmtCompact(string sym, decimal amount)
        {
            var abs = Math.Abs(amount);
            var prefix = amount < 0m ? $"-{sym}" : sym;
            if (abs >= 100000m) return $"{prefix}{abs / 100000m:0.#}L";
            if (abs >= 1000m) return $"{prefix}{abs / 1000m:0.#}k";
            return $"{prefix}{abs:0.##}";
        }

        AnalyticsPdfModel model;
        switch (tab.ToUpperInvariant())
        {
            case "STOCK":
            {
                var s = await GetStockAnalyticsAsync(startDate, endDate, ct);
                var charts = new List<AnalyticsPdfChart>
                {
                    new("Usage Tier Distribution", "Active & moved medicines by dispense frequency",
                        [
                            new("MOST", s.MostCount, $"{s.MostCount}", "#0D9488"),
                            new("MODERATE", s.ModerateCount, $"{s.ModerateCount}", "#0284C7"),
                            new("LEAST", s.LeastCount, $"{s.LeastCount}", "#D97706"),
                            new("DORMANT", s.DormantCount, $"{s.DormantCount}", "#64748B")
                        ])
                };
                var sections = new List<AnalyticsPdfTableSection>
                {
                    new("Unit-Safe Medicine Usage Ranking",
                        ["SKU", "Medicine", "Tier", "Tx", "Dispensed", "Balance", "Days Left", "Δ vs Prior"],
                        s.Rows.Select(r => (IReadOnlyList<string>)
                        [
                            r.Sku,
                            r.Name,
                            r.Tier,
                            r.DispenseTx.ToString(),
                            $"{r.NetDispensed:0.##} {r.Unit}",
                            $"{r.CurrentBalance:0.##} {r.Unit}",
                            r.EstDaysLeft.HasValue ? $"{r.EstDaysLeft}d" : "—",
                            r.PeriodDeltaPct.HasValue ? $"{(r.PeriodDeltaPct >= 0 ? "+" : "")}{r.PeriodDeltaPct:0.#}%" : "—"
                        ]).ToList(),
                        "No medicines found for this period.",
                        [1.0f, 2.4f, 1.0f, 0.6f, 1.3f, 1.3f, 0.9f, 1.0f],
                        [false, false, false, true, true, true, true, true],
                        $"Tiers — MOST: {s.MostCount}  |  MODERATE: {s.ModerateCount}  |  LEAST: {s.LeastCount}  |  DORMANT: {s.DormantCount}")
                };
                model = new AnalyticsPdfModel(
                    "Stock Analytics",
                    range,
                    clinic,
                    [
                        new("Active Meds", s.ActiveMeds.ToString(), "In inventory catalog", "#0284C7"),
                        new("Dispense Tx", s.DispenseTx.ToString(), "Outward stock entries", "#0D9488"),
                        new("Restock Tx", s.RestockTx.ToString(), "Inward stock entries", "#166534"),
                        new("Low / Crit / Out", s.LowCritOutCount.ToString(), "Needs attention", "#B45309"),
                        new("Dormant", s.DormantCount.ToString(), "0 dispenses in range", "#64748B")
                    ],
                    sections,
                    generated,
                    logoAbs, clinicAddress, clinicPhone, clinicRegNo,
                    "Inventory movement, tiers & reorder risk",
                    insights,
                    charts);
                break;
            }
            case "PATIENTS":
            {
                var p = await GetPatientAnalyticsAsync(startDate, endDate, ct);
                var charts = new List<AnalyticsPdfChart>
                {
                    new("Peak Clinic Days", "Finalized visits by weekday",
                        p.PeakDays.Select(d => new AnalyticsPdfBarItem(d.Label.Length > 3 ? d.Label[..3] : d.Label, d.Count, d.Count.ToString(), "#0284C7")).ToList(),
                        EmptyText: "No finalized visits in this period."),
                    new("Top Diagnoses", "Most frequent diagnoses recorded",
                        p.TopDiagnoses.Take(6).Select(d => new AnalyticsPdfBarItem(d.Label.Length > 14 ? d.Label[..13] + "…" : d.Label, d.Count, d.Count.ToString(), "#0D9488")).ToList(),
                        EmptyText: "No diagnoses recorded in this period.")
                };
                var sections = new List<AnalyticsPdfTableSection>
                {
                    new("Appointment Status Breakdown",
                        ["Status", "Count", "Share"],
                        p.AppointmentStatuses.Select(x =>
                        {
                            var totalAppts = p.AppointmentStatuses.Sum(a => a.Count);
                            var share = totalAppts > 0 ? $"{x.Count * 100m / totalAppts:0.#}%" : "0%";
                            return (IReadOnlyList<string>)[x.Status, x.Count.ToString(), share];
                        }).ToList(),
                        "No appointments scheduled in this period.",
                        [2.5f, 1.0f, 1.0f],
                        [false, true, true]),
                    new("Top Diagnoses",
                        ["Diagnosis", "Visits"],
                        p.TopDiagnoses.Select(d => (IReadOnlyList<string>)[d.Label, d.Count.ToString()]).ToList(),
                        "No finalized diagnoses recorded in this period.",
                        [3.5f, 1.0f],
                        [false, true]),
                    new("Visits Per Day",
                        ["Date", "Finalized Visits"],
                        p.VisitsPerDay.Select(v => (IReadOnlyList<string>)[v.Label, v.Count.ToString()]).ToList(),
                        "No finalized visits recorded in this period.",
                        [2.5f, 1.0f],
                        [false, true])
                };
                model = new AnalyticsPdfModel(
                    "Patient & Appointment Analytics",
                    range,
                    clinic,
                    [
                        new("Total Visits", p.TotalVisits.ToString(), "Finalized consultations", "#0284C7"),
                        new("New Patients", p.NewPatients.ToString(), "First visit in range", "#0D9488"),
                        new("Returning Patients", p.ReturningPatients.ToString(), "Repeat visits", "#075985"),
                        new("Cancel / No-Show", p.CancelNoShowRatePct.HasValue ? $"{p.CancelNoShowRatePct:0.0}%" : "—", "Of booked appointments", "#9A3412")
                    ],
                    sections,
                    generated,
                    logoAbs, clinicAddress, clinicPhone, clinicRegNo,
                    "Patient volume, retention & diagnoses",
                    insights,
                    charts);
                break;
            }
            case "EARNINGS":
            {
                var e = await GetEarningsAnalyticsAsync(startDate, endDate, currencyCode, ct);
                var sym = ScaledMath.CurrencySymbol(e.CurrencyCode);
                var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(startDate, endDate);

                // Pull actual stock restock purchases in this period so every rupee of Stock Paid / Payable is itemized
                var restocks = await db.StockTransactions.AsNoTracking()
                    .Include(t => t.Medicine)
                    .Where(t => t.TxType == "RESTOCK_IN"
                             && string.Compare(t.CreatedAt, startUtc) >= 0 && string.Compare(t.CreatedAt, endUtc) < 0)
                    .OrderByDescending(t => t.CreatedAt)
                    .ToListAsync(ct);

                var totalGross = e.ConsultationFees + e.MedicineCharges;
                static string PctOf(decimal part, decimal whole)
                    => whole > 0m ? $"{part * 100m / whole:0.#}%" : "—";

                var charts = new List<AnalyticsPdfChart>
                {
                    new("Revenue vs Stock Spend", $"Comparison in {e.CurrencyCode}",
                        [
                            new("Revenue", e.TotalRevenue, FmtCompact(sym, e.TotalRevenue), "#16A34A"),
                            new("Consult", e.ConsultationFees, FmtCompact(sym, e.ConsultationFees), "#0284C7"),
                            new("Meds", e.MedicineCharges, FmtCompact(sym, e.MedicineCharges), "#0D9488"),
                            new("Stock Paid", e.StockSpendPaid, FmtCompact(sym, e.StockSpendPaid), "#DC2626"),
                            new("Payable", e.StockPayableUnpaid, FmtCompact(sym, e.StockPayableUnpaid), "#EA580C"),
                            new("Net Flow", e.NetCashFlow, FmtCompact(sym, e.NetCashFlow), e.NetCashFlow >= 0m ? "#0F766E" : "#991B1B")
                        ]),
                    new("Daily Revenue Trend", "Collected net revenue per day",
                        e.DailyTrend.Select(d =>
                        {
                            var lbl = DateOnly.TryParse(d.Date, out var dt) ? dt.ToString("dd MMM") : d.Date;
                            return new AnalyticsPdfBarItem(lbl, d.Amount, FmtCompact(sym, d.Amount), "#0D9488");
                        }).ToList(),
                        IsLineChart: true,
                        EmptyText: "No paid consultations recorded in this period.")
                };

                var summaryRows = new List<IReadOnlyList<string>>
                {
                    new[] { "Consultation Fees (Gross)", FmtMoney(sym, e.ConsultationFees), PctOf(e.ConsultationFees, totalGross), $"{e.PaidVisits} paid visit(s)" },
                    new[] { "Medicine Charges (Gross)", FmtMoney(sym, e.MedicineCharges), PctOf(e.MedicineCharges, totalGross), "Dispensed in-clinic" },
                    new[] { "Discounts Applied", e.Discounts > 0m ? $"-{sym}{e.Discounts:N2}" : FmtMoney(sym, 0m), PctOf(e.Discounts, totalGross), "On paid consultations" },
                    new[] { "Total Revenue (Net)", FmtMoney(sym, e.TotalRevenue), "—", "Consult + Meds − Discounts" },
                    new[] { "Pending Patient Receivables", FmtMoney(sym, e.PendingUnpaid), "—", $"{e.UnpaidVisits} unpaid visit(s)" },
                    new[] { "Stock Spend (Paid)", FmtMoney(sym, e.StockSpendPaid), "—", $"{restocks.Count(t => t.PaymentStatus == "PAID")} paid purchase(s)" },
                    new[] { "Stock Payable (Unpaid)", FmtMoney(sym, e.StockPayableUnpaid), "—", $"{restocks.Count(t => t.PaymentStatus == "UNPAID")} open bill(s)" },
                    new[] { "Net Cash Flow", FmtMoney(sym, e.NetCashFlow), "—", "Total Revenue − Stock Paid" }
                };

                var stockRows = restocks.Select(t =>
                {
                    var dtLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(t.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy");
                    var medName = t.Medicine is null ? "—" : t.Medicine.GenericName;
                    var unit = t.Medicine?.BaseUnit ?? "";
                    var qty = $"{ScaledMath.FromMilliUnits(t.QuantityDeltaMilli):0.##} {unit}".Trim();
                    var sup = string.IsNullOrWhiteSpace(t.SupplierName) ? "—" : t.SupplierName;
                    var status = string.IsNullOrWhiteSpace(t.PaymentStatus) ? "—" : t.PaymentStatus;
                    var amt = t.TotalCostMinor.HasValue ? FmtMoney(sym, ScaledMath.FromMinorUnits(t.TotalCostMinor.Value)) : "—";
                    return (IReadOnlyList<string>)[dtLocal, medName, sup, qty, status, amt];
                }).ToList();

                var totalModeCount = e.PaymentModeMix.Sum(x => x.Count);
                var modeRows = e.PaymentModeMix.Select(pm =>
                    (IReadOnlyList<string>)[pm.Label, pm.Count.ToString(), totalModeCount > 0 ? $"{pm.Count * 100m / totalModeCount:0.#}%" : "0%"]).ToList();

                var sections = new List<AnalyticsPdfTableSection>
                {
                    new("Financial Summary Breakdown",
                        ["Line Item", $"Amount ({e.CurrencyCode})", "% of Gross", "Notes"],
                        summaryRows,
                        ColumnWeights: [2.4f, 1.3f, 0.9f, 2.0f],
                        RightAlignColumns: [false, true, true, false]),
                    new("Stock Purchases & Supplier Payments",
                        ["Date", "Medicine", "Supplier", "Qty", "Status", "Amount"],
                        stockRows,
                        "No stock restock transactions recorded in this period.",
                        [1.1f, 1.8f, 1.8f, 1.0f, 0.9f, 1.2f],
                        [false, false, false, true, false, true],
                        restocks.Count > 0 ? $"{restocks.Count} restock entry/entries  •  Paid: {FmtMoney(sym, e.StockSpendPaid)}  •  Unpaid: {FmtMoney(sym, e.StockPayableUnpaid)}" : null),
                    new("Payment Mode Mix (Paid Visits > 0)",
                        ["Payment Mode", "Visits", "Share"],
                        modeRows,
                        "No paid consultations recorded in this period.",
                        [2.5f, 1.0f, 1.0f],
                        [false, true, true],
                        $"Visits: {e.PaidVisits} paid  |  {e.UnpaidVisits} unpaid  |  {e.WaivedVisits} waived  •  Discounts: {FmtMoney(sym, e.Discounts)}"),
                    new("Daily Collections Ledger",
                        ["Date", $"Collected ({e.CurrencyCode})"],
                        e.DailyTrend.Select(x => (IReadOnlyList<string>)[x.Date, FmtMoney(sym, x.Amount)]).ToList(),
                        "No daily revenue collected in this period.",
                        [2.5f, 1.5f],
                        [false, true])
                };

                model = new AnalyticsPdfModel(
                    "Earnings & Cash Flow Report",
                    range,
                    clinic,
                    [
                        new("Total Revenue (Net)", FmtMoney(sym, e.TotalRevenue), $"{e.PaidVisits} paid visit(s)", "#166534"),
                        new("Consult Fees", FmtMoney(sym, e.ConsultationFees), "Gross consultation fees", "#0284C7"),
                        new("Medicine Charges", FmtMoney(sym, e.MedicineCharges), "Gross dispensed charges", "#0D9488"),
                        new("Avg Revenue / Visit", e.AvgRevenuePerVisit.HasValue ? FmtMoney(sym, e.AvgRevenuePerVisit.Value) : "—", "Non-zero paid visits", "#334155"),
                        new("Pending (Unpaid)", FmtMoney(sym, e.PendingUnpaid), $"{e.UnpaidVisits} unpaid visit(s)", "#9A3412"),
                        new("Stock Spend (Paid)", FmtMoney(sym, e.StockSpendPaid), "Supplier bills paid", "#991B1B"),
                        new("Stock Payable", FmtMoney(sym, e.StockPayableUnpaid), "Open supplier bills", "#B45309"),
                        new("Net Cash Flow", FmtMoney(sym, e.NetCashFlow), "Revenue − Stock Paid", e.NetCashFlow >= 0m ? "#0F766E" : "#991B1B")
                    ],
                    sections,
                    generated,
                    logoAbs, clinicAddress, clinicPhone, clinicRegNo,
                    $"Currency: {e.CurrencyCode}  •  Paid/Unpaid Visits: {e.PaidVisits}/{e.UnpaidVisits}",
                    insights,
                    charts);
                break;
            }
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
