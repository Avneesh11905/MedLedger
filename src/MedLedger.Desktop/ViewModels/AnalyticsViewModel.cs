using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.ViewModels;

public sealed record BarItemVm(string Label, int Count, double BarWidth);

public partial class AnalyticsViewModel : ViewModelBase
{
    private readonly IAnalyticsService _analytics;
    private readonly IFileDialogService _dialogs;

    [ObservableProperty] private DateTime? _startDate = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
    [ObservableProperty] private DateTime? _endDate = DateTime.Today;
    [ObservableProperty] private string _currencyCode = "INR";
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _exportEmail = "";

    // Stock KPIs
    [ObservableProperty] private int _activeMeds;
    [ObservableProperty] private int _dispenseTx;
    [ObservableProperty] private int _restockTx;
    [ObservableProperty] private int _lowCritOutCount;
    [ObservableProperty] private int _dormantCount;
    [ObservableProperty] private string _tierSummary = "MOST: 0 | MOD: 0 | LEAST: 0";

    // Patient KPIs
    [ObservableProperty] private int _totalVisits;
    [ObservableProperty] private int _newPatients;
    [ObservableProperty] private int _returningPatients;
    [ObservableProperty] private string _cancelNoShowRate = "—";

    // Earnings KPIs
    [ObservableProperty] private string _totalRevenueText = "₹0.00";
    [ObservableProperty] private string _consultFeesText = "₹0.00";
    [ObservableProperty] private string _medChargesText = "₹0.00";
    [ObservableProperty] private string _discountsText = "₹0.00";
    [ObservableProperty] private string _pendingUnpaidText = "₹0.00";
    [ObservableProperty] private string _avgPerVisitText = "—";
    [ObservableProperty] private string _visitCountsText = "0 paid | 0 unpaid | 0 waived";

    public ObservableCollection<string> Insights { get; } = [];
    public ObservableCollection<StockTierRow> StockRows { get; } = [];
    public ObservableCollection<StatusCount> AppointmentStatuses { get; } = [];
    public ObservableCollection<BarItemVm> TopDiagnoses { get; } = [];
    public ObservableCollection<BarItemVm> PeakDays { get; } = [];
    public ObservableCollection<BarItemVm> PaymentModes { get; } = [];

    public AnalyticsViewModel(IAnalyticsService analytics, IFileDialogService dialogs)
    {
        _analytics = analytics;
        _dialogs = dialogs;
    }

    private string CurrentTabKey => SelectedTabIndex switch { 1 => "PATIENTS", 2 => "EARNINGS", _ => "STOCK" };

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
        IsBusy = true;
        try
        {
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
            TierSummary = $"MOST: {stock.MostCount} | MODERATE: {stock.ModerateCount} | LEAST: {stock.LeastCount}";
            StockRows.Clear();
            foreach (var r in stock.Rows) StockRows.Add(r);

            var pts = await _analytics.GetPatientAnalyticsAsync(start, end);
            TotalVisits = pts.TotalVisits;
            NewPatients = pts.NewPatients;
            ReturningPatients = pts.ReturningPatients;
            CancelNoShowRate = pts.CancelNoShowRatePct.HasValue ? $"{pts.CancelNoShowRatePct:0.0}%" : "—";

            AppointmentStatuses.Clear();
            foreach (var s in pts.AppointmentStatuses) AppointmentStatuses.Add(s);

            TopDiagnoses.Clear();
            var maxDx = pts.TopDiagnoses.Count > 0 ? pts.TopDiagnoses.Max(x => x.Count) : 1;
            foreach (var d in pts.TopDiagnoses) TopDiagnoses.Add(new BarItemVm(d.Label, d.Count, Math.Max(12, d.Count * 180.0 / maxDx)));

            PeakDays.Clear();
            var maxDay = pts.PeakDays.Count > 0 ? pts.PeakDays.Max(x => x.Count) : 1;
            foreach (var d in pts.PeakDays) PeakDays.Add(new BarItemVm(d.Label, d.Count, Math.Max(12, d.Count * 180.0 / maxDay)));

            var earn = await _analytics.GetEarningsAnalyticsAsync(start, end, cur);
            var sym = SharedKernel.ScaledMath.CurrencySymbol(earn.CurrencyCode);
            TotalRevenueText = $"{sym}{earn.TotalRevenue:N2}";
            ConsultFeesText = $"{sym}{earn.ConsultationFees:N2}";
            MedChargesText = $"{sym}{earn.MedicineCharges:N2}";
            DiscountsText = $"{sym}{earn.Discounts:N2}";
            PendingUnpaidText = $"{sym}{earn.PendingUnpaid:N2}";
            AvgPerVisitText = earn.AvgRevenuePerVisit.HasValue ? $"{sym}{earn.AvgRevenuePerVisit:N2}" : "—";
            VisitCountsText = $"{earn.PaidVisits} paid | {earn.UnpaidVisits} unpaid | {earn.WaivedVisits} waived";

            PaymentModes.Clear();
            var maxPm = earn.PaymentModeMix.Count > 0 ? earn.PaymentModeMix.Max(x => x.Count) : 1;
            foreach (var pm in earn.PaymentModeMix) PaymentModes.Add(new BarItemVm(pm.Label, pm.Count, Math.Max(12, pm.Count * 180.0 / maxPm)));
        }
        catch (Exception ex)
        {
            SetError($"Failed to load analytics: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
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
