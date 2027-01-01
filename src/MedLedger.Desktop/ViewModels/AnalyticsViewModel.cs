using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Controls;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.ViewModels;

public sealed record BarItemVm(string Label, int Count, double BarWidth);

public partial class AnalyticsViewModel : ViewModelBase
{
    private readonly IAnalyticsService _analytics;
    private readonly IFileDialogService _dialogs;
    private readonly ISettingsService _settings;

    [ObservableProperty] private DateTime? _startDate = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
    [ObservableProperty] private DateTime? _endDate = DateTime.Today;
    [ObservableProperty] private string _currencyCode = "INR";
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _exportEmail = "";
    [ObservableProperty] private bool _isEmailConfigured;

    // Stock KPIs
    [ObservableProperty] private int _activeMeds;
    [ObservableProperty] private int _dispenseTx;
    [ObservableProperty] private int _restockTx;
    [ObservableProperty] private int _lowCritOutCount;
    [ObservableProperty] private int _dormantCount;
    [ObservableProperty] private string _tierSummary = "Most used: 0  •  Occasional: 0  •  Rare: 0";

    // Patient KPIs
    [ObservableProperty] private int _totalVisits;
    [ObservableProperty] private int _newPatients;
    [ObservableProperty] private int _returningPatients;
    [ObservableProperty] private string _cancelNoShowRate = "—";

    // Earnings KPIs
    [ObservableProperty] private string _totalRevenueText = "₹0.00";
    [ObservableProperty] private string _consultFeesText = "₹0.00";
    [ObservableProperty] private string _medChargesText = "₹0.00";
    [ObservableProperty] private string _pendingUnpaidText = "₹0.00";
    [ObservableProperty] private string _avgPerVisitText = "—";
    [ObservableProperty] private string _stockSpendPaidText = "₹0.00";
    [ObservableProperty] private string _stockPayableUnpaidText = "₹0.00";
    [ObservableProperty] private string _netCashFlowText = "₹0.00";
    [ObservableProperty] private string _currencySymbol = "₹";
    [ObservableProperty] private IReadOnlyList<ChartPoint> _dailyRevenueSeries = [];
    [ObservableProperty] private IReadOnlyList<ChartPoint> _monthlyRevenueSeries = [];
    [ObservableProperty] private IReadOnlyList<ChartPoint> _cashFlowSeries = [];

    public ObservableCollection<string> Insights { get; } = [];
    public ObservableCollection<StockTierRow> StockRows { get; } = [];
    public ObservableCollection<BarItemVm> TopDiagnoses { get; } = [];
    public ObservableCollection<BarItemVm> PeakDays { get; } = [];

    public AnalyticsViewModel(IAnalyticsService analytics, IFileDialogService dialogs, ISettingsService settings)
    {
        _analytics = analytics;
        _dialogs = dialogs;
        _settings = settings;
    }

    // Tab order: 0 = Earnings / Revenue, 1 = Patients & Appointments, 2 = Stock
    private string CurrentTabKey => SelectedTabIndex switch { 1 => "PATIENTS", 2 => "STOCK", _ => "EARNINGS" };

    [RelayCommand]
    public async Task ApplyPresetAsync(string preset)
    {
        var today = DateTime.Today;
        switch (preset)
        {
            case "THIS_MONTH":
                StartDate = new DateTime(today.Year, today.Month, 1);
                EndDate = today;
                break;
            case "LAST_MONTH":
                var firstPrev = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                StartDate = firstPrev;
                EndDate = firstPrev.AddMonths(1).AddDays(-1);
                break;
            case "LAST_30":
                StartDate = today.AddDays(-29);
                EndDate = today;
                break;
            case "THIS_YEAR":
                StartDate = new DateTime(today.Year, 1, 1);
                EndDate = today;
                break;
        }
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            IsEmailConfigured = await DesktopShell.IsSmtpConfiguredAsync(_settings);
            var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
            var end = DateOnly.FromDateTime(EndDate ?? DateTime.Today);
            if (end < start) { SetError("End date must be on or after start date."); return; }

            var cur = string.IsNullOrWhiteSpace(CurrencyCode) ? "INR" : CurrencyCode.Trim().ToUpperInvariant();

            Insights.Clear();
            foreach (var line in await _analytics.GetClinicInsightsAsync(start, end, cur))
                Insights.Add(line);

            var stock = await _analytics.GetStockAnalyticsAsync(start, end);
            ActiveMeds = stock.ActiveMeds;
            DispenseTx = stock.DispenseTx;
            RestockTx = stock.RestockTx;
            LowCritOutCount = stock.LowCritOutCount;
            DormantCount = stock.DormantCount;
            TierSummary = $"Most used: {stock.MostCount}  •  Occasional: {stock.ModerateCount}  •  Rare: {stock.LeastCount}";
            StockRows.Clear();
            foreach (var r in stock.Rows) StockRows.Add(r);

            var pts = await _analytics.GetPatientAnalyticsAsync(start, end);
            TotalVisits = pts.TotalVisits;
            NewPatients = pts.NewPatients;
            ReturningPatients = pts.ReturningPatients;
            CancelNoShowRate = pts.CancelNoShowRatePct.HasValue ? $"{pts.CancelNoShowRatePct:0.0}%" : "—";

            TopDiagnoses.Clear();
            var maxDx = pts.TopDiagnoses.Count > 0 ? pts.TopDiagnoses.Max(x => x.Count) : 1;
            foreach (var d in pts.TopDiagnoses) TopDiagnoses.Add(new BarItemVm(d.Label, d.Count, Math.Max(12, d.Count * 180.0 / maxDx)));

            PeakDays.Clear();
            var maxDay = pts.PeakDays.Count > 0 ? pts.PeakDays.Max(x => x.Count) : 1;
            foreach (var d in pts.PeakDays) PeakDays.Add(new BarItemVm(d.Label, d.Count, Math.Max(12, d.Count * 180.0 / maxDay)));

            var earn = await _analytics.GetEarningsAnalyticsAsync(start, end, cur);
            var sym = SharedKernel.ScaledMath.CurrencySymbol(earn.CurrencyCode);
            CurrencySymbol = sym;
            TotalRevenueText = $"{sym}{earn.TotalRevenue:N2}";
            ConsultFeesText = $"{sym}{earn.ConsultationFees:N2}";
            MedChargesText = $"{sym}{earn.MedicineCharges:N2}";
            PendingUnpaidText = $"{sym}{earn.PendingUnpaid:N2}";
            AvgPerVisitText = earn.AvgRevenuePerVisit.HasValue ? $"{sym}{earn.AvgRevenuePerVisit:N2}" : "—";
            StockSpendPaidText = $"{sym}{earn.StockSpendPaid:N2}";
            StockPayableUnpaidText = $"{sym}{earn.StockPayableUnpaid:N2}";
            NetCashFlowText = $"{sym}{earn.NetCashFlow:N2}";

            // Daily earnings line/area series
            DailyRevenueSeries = earn.DailyTrend
                .Select(d =>
                {
                    var lbl = DateOnly.TryParse(d.Date, out var dt) ? dt.ToString("dd MMM", CultureInfo.InvariantCulture) : d.Date;
                    return new ChartPoint(lbl, d.Amount);
                })
                .ToList();

            // Monthly earnings bar series (aggregated from daily trend)
            MonthlyRevenueSeries = earn.DailyTrend
                .GroupBy(d => DateOnly.TryParse(d.Date, out var dt) ? new DateOnly(dt.Year, dt.Month, 1) : DateOnly.MinValue)
                .Where(g => g.Key != DateOnly.MinValue)
                .OrderBy(g => g.Key)
                .Select(g => new ChartPoint(g.Key.ToString("MMM yy", CultureInfo.InvariantCulture), g.Sum(x => x.Amount), "#0284C7"))
                .ToList();

            // Revenue vs Stock Spend comparison bar chart (always shows real clinic totals!)
            CashFlowSeries =
            [
                new("Revenue", earn.TotalRevenue, "#16A34A"),
                new("Consult", earn.ConsultationFees, "#0284C7"),
                new("Meds", earn.MedicineCharges, ThemeManager.Pick("#0F766E", "#2DD4BF")),
                new("Stock Paid", earn.StockSpendPaid, "#DC2626"),
                new("Payable", earn.StockPayableUnpaid, "#EA580C"),
                new("Net Flow", earn.NetCashFlow, earn.NetCashFlow >= 0m ? ThemeManager.Pick("#0F766E", "#2DD4BF") : ThemeManager.Pick("#991B1B", "#FCA5A5"))
            ];
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading analytics"));
        }
    }

    [RelayCommand]
    public async Task ExportCsvAsync()
    {
        var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
        var end = DateOnly.FromDateTime(EndDate ?? DateTime.Today);
        var suggested = $"MedLedger_{CurrentTabKey}_{start:yyyyMMdd}_{end:yyyyMMdd}.csv";
        var dest = await _dialogs.PickSaveFileAsync("Save Analytics CSV", suggested, "csv", "CSV Files", "*.csv");
        if (string.IsNullOrWhiteSpace(dest)) return;
        var res = await _analytics.ExportCsvAsync(CurrentTabKey, start, end, dest, CurrencyCode);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported CSV to {res.Value}");
        DesktopShell.OpenUrlOrFile(res.Value!);
    }

    [RelayCommand]
    public async Task ExportPdfAsync()
    {
        var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
        var end = DateOnly.FromDateTime(EndDate ?? DateTime.Today);
        var suggested = $"MedLedger_{CurrentTabKey}_{start:yyyyMMdd}_{end:yyyyMMdd}.pdf";
        var dest = await _dialogs.PickSaveFileAsync("Save Analytics PDF", suggested, "pdf", "PDF Files", "*.pdf");
        if (string.IsNullOrWhiteSpace(dest)) return;
        var res = await _analytics.ExportPdfAsync(CurrentTabKey, start, end, dest, CurrencyCode);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported PDF to {res.Value}");
        DesktopShell.OpenUrlOrFile(res.Value!);
    }

    [RelayCommand]
    public async Task EmailSummaryAsync()
    {
        if (string.IsNullOrWhiteSpace(ExportEmail)) { SetError("Enter recipient email first."); return; }
        var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
        var end = DateOnly.FromDateTime(EndDate ?? DateTime.Today);
        var res = await _analytics.EmailSummaryAsync(CurrentTabKey, start, end, ExportEmail.Trim(), CurrencyCode);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Analytics email status: {res.Value!.Status}.");
    }
}
