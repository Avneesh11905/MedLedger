using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record StockTierRow(Guid MedicineId, string Sku, string Name, string Unit, string Tier, int DispenseTx, decimal NetDispensed, decimal? PeriodDeltaPct, decimal CurrentBalance, int? EstDaysLeft);
public sealed record StockAnalyticsDto(int ActiveMeds, int DispenseTx, int RestockTx, int LowCritOutCount, int DormantCount, int MostCount, int ModerateCount, int LeastCount, IReadOnlyList<StockTierRow> Rows);
public sealed record StatusCount(string Status, int Count);
public sealed record NameCount(string Label, int Count);
public sealed record PatientAnalyticsDto(int TotalVisits, int NewPatients, int ReturningPatients, decimal? CancelNoShowRatePct, IReadOnlyList<NameCount> VisitsPerDay, IReadOnlyList<StatusCount> AppointmentStatuses, IReadOnlyList<NameCount> TopDiagnoses, IReadOnlyList<NameCount> PeakDays);
public sealed record EarningsAnalyticsDto(
    string CurrencyCode,
    decimal TotalRevenue,
    decimal ConsultationFees,
    decimal MedicineCharges,
    decimal Discounts,
    decimal PendingUnpaid,
    int PaidVisits,
    int UnpaidVisits,
    int WaivedVisits,
    decimal? AvgRevenuePerVisit,
    IReadOnlyList<NameCount> PaymentModeMix,
    IReadOnlyList<(string Date, decimal Amount)> DailyTrend,
    decimal StockSpendPaid = 0m,
    decimal StockPayableUnpaid = 0m,
    decimal NetCashFlow = 0m);

public interface IAnalyticsService
{
    Task<IReadOnlyList<string>> GetClinicInsightsAsync(DateOnly startDate, DateOnly endDate, string? currencyCode = null, CancellationToken ct = default);
    Task<StockAnalyticsDto> GetStockAnalyticsAsync(DateOnly startDate, DateOnly endDate, CancellationToken ct = default);
    Task<PatientAnalyticsDto> GetPatientAnalyticsAsync(DateOnly startDate, DateOnly endDate, CancellationToken ct = default);
    Task<EarningsAnalyticsDto> GetEarningsAnalyticsAsync(DateOnly startDate, DateOnly endDate, string? currencyCode = null, CancellationToken ct = default);
    Task<Result<string>> ExportCsvAsync(string tab, DateOnly startDate, DateOnly endDate, string destPath, string? currencyCode = null, CancellationToken ct = default);
    Task<Result<string>> ExportPdfAsync(string tab, DateOnly startDate, DateOnly endDate, string destPath, string? currencyCode = null, CancellationToken ct = default);
    Task<Result<NotificationOutbox>> EmailSummaryAsync(string tab, DateOnly startDate, DateOnly endDate, string toEmail, string? currencyCode = null, CancellationToken ct = default);
}
