using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ClinicTreatmentItem(string Name, decimal Fee, Guid? Id = null)
{
    public override string ToString() => Name == "None" ? "None" : $"{Name} ({Fee:N2})";
}

public sealed record TreatmentRowVm(Guid Id, string Name, decimal Fee, string CurrencySymbol, string CreatedAt = "")
{
    public string FeeText => $"{CurrencySymbol}{Fee:N2}";
}

public partial class TreatmentsViewModel : ViewModelBase
{
    private readonly ITreatmentService _treatments;
    private readonly ISettingsService _settings;
    private readonly IFileDialogService _dialogs;
    private readonly List<TreatmentRowVm> _allItems = [];
    private string _currencySymbol = "₹";

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _sortMode = "Name A–Z";
    public string[] SortOptions { get; } = ["Name A–Z", "Added Order"];
    [ObservableProperty] private string _newTreatmentName = "";
    [ObservableProperty] private decimal _newTreatmentFee;

    [ObservableProperty] private bool _isEditing;
    private Guid? _editingId;
    [ObservableProperty] private string _editName = "";
    [ObservableProperty] private decimal _editFee;

    [ObservableProperty] private string _currencySymbolDisplay = "₹";
    [ObservableProperty] private string _countSummary = "0 treatments";
    [ObservableProperty] private int _totalTreatments;
    [ObservableProperty] private string _avgFeeText = "₹0.00";
    [ObservableProperty] private string _minFeeText = "₹0.00";
    [ObservableProperty] private string _maxFeeText = "₹0.00";
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _hasFilteredItems;

    public ObservableCollection<TreatmentRowVm> FilteredTreatments { get; } = [];

    public TreatmentsViewModel(ITreatmentService treatments, ISettingsService settings, IFileDialogService dialogs)
    {
        _treatments = treatments;
        _settings = settings;
        _dialogs = dialogs;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnSortModeChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var code = await _settings.GetAsync(SettingsKeys.CurrencyCode, DomainConstants.DefaultCurrency);
            _currencySymbol = ScaledMath.CurrencySymbol(code);
            CurrencySymbolDisplay = _currencySymbol;

            _allItems.Clear();
            var rows = await _treatments.SearchAsync(null);
            foreach (var t in rows)
                _allItems.Add(new TreatmentRowVm(t.Id, t.Name, ScaledMath.FromMinorUnits(t.FeeMinor), _currencySymbol, t.CreatedAt));

            ApplyFilter();
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading treatments"));
        }
    }

    [RelayCommand]
    public async Task AddTreatmentAsync()
    {
        var res = await _treatments.CreateAsync(new TreatmentUpsertCommand(NewTreatmentName, NewTreatmentFee));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }

        NewTreatmentName = "";
        NewTreatmentFee = 0;
        SetInfo($"Added treatment: {res.Value!.Name}.");
        await LoadAsync();
    }

    [RelayCommand]
    public void StartEdit(TreatmentRowVm row)
    {
        _editingId = row.Id;
        EditName = row.Name;
        EditFee = row.Fee;
        IsEditing = true;
    }

    [RelayCommand]
    public async Task SaveEditAsync()
    {
        if (!IsEditing || !_editingId.HasValue) return;
        var res = await _treatments.UpdateAsync(_editingId.Value, new TreatmentUpsertCommand(EditName, EditFee));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }

        CancelEdit();
        SetInfo($"Updated treatment: {res.Value!.Name}.");
        await LoadAsync();
    }

    [RelayCommand]
    public void CancelEdit()
    {
        IsEditing = false;
        _editingId = null;
        EditName = "";
        EditFee = 0;
    }

    [RelayCommand]
    public async Task RemoveTreatmentAsync(TreatmentRowVm row)
    {
        var ok = await ConfirmAsync(
            "Remove Treatment?",
            $"Remove '{row.Name}' ({row.FeeText}) from your clinic treatments catalog? Past finalized consultations will keep their saved amounts.",
            confirmLabel: "Remove",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _treatments.DeleteAsync(row.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }

        if (_editingId == row.Id) CancelEdit();
        SetInfo($"Removed treatment: {row.Name}.");
        await LoadAsync();
    }

    private void ApplyFilter()
    {
        var q = SearchQuery.Trim();
        var ordered = SortMode == "Added Order"
            ? _allItems.OrderBy(t => t.CreatedAt).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            : _allItems.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase);

        FilteredTreatments.Clear();
        foreach (var row in ordered)
        {
            if (!string.IsNullOrEmpty(q) && !row.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredTreatments.Add(row);
        }

        HasItems = _allItems.Count > 0;
        HasFilteredItems = FilteredTreatments.Count > 0;
        TotalTreatments = _allItems.Count;
        CountSummary = _allItems.Count == 1 ? "1 treatment" : $"{_allItems.Count} treatments";
        if (_allItems.Count > 0)
        {
            AvgFeeText = $"{_currencySymbol}{_allItems.Average(x => x.Fee):N2}";
            MinFeeText = $"{_currencySymbol}{_allItems.Min(x => x.Fee):N2}";
            MaxFeeText = $"{_currencySymbol}{_allItems.Max(x => x.Fee):N2}";
        }
        else
        {
            AvgFeeText = $"{_currencySymbol}0.00";
            MinFeeText = $"{_currencySymbol}0.00";
            MaxFeeText = $"{_currencySymbol}0.00";
        }
    }

    [RelayCommand]
    public async Task ExportTreatmentsCsvAsync()
    {
        var suggested = $"MedLedger_Treatments_{DateTime.Now:yyyyMMdd}.xlsx";
        var dest = await _dialogs.PickSaveFileAsync("Export Treatments to Excel", suggested, "xlsx", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _treatments.ExportTreatmentsCsvAsync(dest);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported {res.Value} treatment(s) to {Path.GetFileName(dest)}.");
        DesktopShell.OpenUrlOrFile(dest);
    }

    [RelayCommand]
    public async Task ImportTreatmentsCsvAsync()
    {
        var src = await _dialogs.PickOpenFileAsync("Import Treatments from Excel", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(src)) return;

        var res = await _treatments.ImportTreatmentsCsvAsync(src);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        var summary = $"Import complete: {res.Value!.ImportedCount} imported, {res.Value.SkippedCount} skipped.";
        if (res.Value.Errors.Count > 0)
            summary += $" First issue: {res.Value.Errors[0]}";
        SetInfo(summary);
        await LoadAsync();
    }

    public Action<SampleCsvPreview>? SampleCsvPreviewHandler { get; set; }

    [RelayCommand]
    public void DownloadSampleCsv()
        => SampleCsvPreviewHandler?.Invoke(SampleCsvHelper.TreatmentsPreview);
}
