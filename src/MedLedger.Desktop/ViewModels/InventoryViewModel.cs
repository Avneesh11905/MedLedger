using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record MedicineRow(Guid Id, string Sku, string Name, string BaseUnit, string BalanceText, string ThresholdText, string PriceText, string Status, string DisplayStatus, bool IsActive);
public sealed record LedgerRow(string CreatedAtLocal, string TxType, string DeltaText, string BalanceAfterText, string Batch, string Reason);

public partial class InventoryViewModel : ViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IFileDialogService _dialogs;

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _statusFilter = "ALL";
    [ObservableProperty] private bool _includeInactive;
    [ObservableProperty] private MedicineRow? _selectedMedicine;

    // Editor state
    [ObservableProperty] private bool _isEditorOpen;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private Guid? _editingId;
    [ObservableProperty] private string _sku = "";
    [ObservableProperty] private string _genericName = "";
    [ObservableProperty] private string _brandName = "";
    [ObservableProperty] private string _category = "";
    [ObservableProperty] private string _strengthForm = "";
    [ObservableProperty] private string _manufacturer = "";
    [ObservableProperty] private decimal _unitCost;
    [ObservableProperty] private decimal _unitPrice;
    [ObservableProperty] private string _baseUnit = "TABLET";
    [ObservableProperty] private string _packUnit = "";
    [ObservableProperty] private decimal _packSize;
    [ObservableProperty] private bool _pricesPerPack;
    [ObservableProperty] private decimal _lowThreshold = 20;
    [ObservableProperty] private decimal _criticalThreshold = 5;
    [ObservableProperty] private decimal _openingStock;

    public bool IsCreatingNew => !IsEditing;
    public bool IsLedgerVisible => !IsEditorOpen && !IsRestockOpen && !IsAdjustOpen;
    public bool HasPackConfig => !string.IsNullOrWhiteSpace(PackUnit) && PackSize > 0;
    public string PerUnitPriceHint => HasPackConfig && PricesPerPack
        ? $"→ Saved per {BaseUnit}: Cost {UnitCost / PackSize:0.00}  |  Selling {UnitPrice / PackSize:0.00}"
        : $"Prices are per 1 {BaseUnit}.";

    // Restock / Adjust
    [ObservableProperty] private bool _isRestockOpen;
    [ObservableProperty] private decimal _restockQty = 10;
    [ObservableProperty] private string _restockUnit = "TABLET";
    [ObservableProperty] private string _batchNumber = "";
    [ObservableProperty] private DateTime? _expiryDateValue;
    [ObservableProperty] private string _restockReason = "";

    [ObservableProperty] private bool _isAdjustOpen;
    [ObservableProperty] private string _adjustTxType = "MANUAL_ADJUSTMENT_OUT";
    [ObservableProperty] private decimal _adjustQty = 1;
    [ObservableProperty] private string _adjustReason = "";

    [ObservableProperty] private string _csvImportPath = "";

    public string[] StatusFilters { get; } = ["ALL", "IN_STOCK", "LOW_STOCK", "CRITICAL", "OUT_OF_STOCK"];
    public string[] UnitOptions { get; } = DomainConstants.ValidUnits;
    public string[] PackUnitOptions { get; } = ["", .. DomainConstants.ValidUnits];
    public string[] AdjustTypes { get; } = ["MANUAL_ADJUSTMENT_IN", "MANUAL_ADJUSTMENT_OUT", "EXPIRED_WRITE_OFF"];

    public ObservableCollection<MedicineRow> Medicines { get; } = [];
    public ObservableCollection<LedgerRow> Ledger { get; } = [];

    public InventoryViewModel(IInventoryService inventory, IFileDialogService dialogs)
    {
        _inventory = inventory;
        _dialogs = dialogs;
    }

    partial void OnStatusFilterChanged(string value) => _ = LoadAsync();
    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();
    partial void OnPackUnitChanged(string value) => NotifyPriceHints();
    partial void OnPackSizeChanged(decimal value) => NotifyPriceHints();
    partial void OnPricesPerPackChanged(bool value) => NotifyPriceHints();
    partial void OnUnitCostChanged(decimal value) => NotifyPriceHints();
    partial void OnUnitPriceChanged(decimal value) => NotifyPriceHints();
    partial void OnBaseUnitChanged(string value) => NotifyPriceHints();

    partial void OnIsEditorOpenChanged(bool value) => OnPropertyChanged(nameof(IsLedgerVisible));
    partial void OnIsRestockOpenChanged(bool value) => OnPropertyChanged(nameof(IsLedgerVisible));
    partial void OnIsAdjustOpenChanged(bool value) => OnPropertyChanged(nameof(IsLedgerVisible));

    private void CloseAllPanels()
    {
        IsEditorOpen = false;
        IsRestockOpen = false;
        IsAdjustOpen = false;
    }

    private void NotifyPriceHints()
    {
        OnPropertyChanged(nameof(HasPackConfig));
        OnPropertyChanged(nameof(PerUnitPriceHint));
    }
    partial void OnSelectedMedicineChanged(MedicineRow? value)
    {
        if (value != null) _ = LoadLedgerAsync(value.Id);
        else Ledger.Clear();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var prevId = SelectedMedicine?.Id;
            var filter = StatusFilter == "ALL" ? null : StatusFilter;
            var meds = await _inventory.SearchMedicinesAsync(SearchQuery, filter, IncludeInactive);
            Medicines.Clear();
            foreach (var m in meds)
            {
                var st = StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli);
                Medicines.Add(new MedicineRow(
                    m.Id, m.Sku,
                    string.IsNullOrWhiteSpace(m.BrandName) ? m.GenericName : $"{m.GenericName} ({m.BrandName})",
                    m.BaseUnit,
                    ScaledMath.FormatQuantity(m.CurrentQuantityMilli, m.BaseUnit),
                    $"L:{ScaledMath.FromMilliUnits(m.LowThresholdMilli):0.##} / C:{ScaledMath.FromMilliUnits(m.CriticalThresholdMilli):0.##}",
                    m.UnitPriceMinor.HasValue ? ScaledMath.FormatMoney(m.UnitPriceMinor.Value, "INR") : "—",
                    st,
                    StockStatus.ToDisplayLabel(st),
                    m.IsActive));
            }

            if (prevId.HasValue)
                SelectedMedicine = Medicines.FirstOrDefault(m => m.Id == prevId.Value);
        }
        catch (Exception ex)
        {
            SetError($"Failed to load inventory: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadLedgerAsync(Guid medicineId)
    {
        Ledger.Clear();
        var unit = SelectedMedicine?.BaseUnit ?? "UNIT";
        var page = await _inventory.GetLedgerAsync(medicineId, 1, 50);
        foreach (var tx in page.Items)
        {
            var local = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(tx.CreatedAt), TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm");
            var sign = tx.QuantityDeltaMilli >= 0 ? "+" : "";
            Ledger.Add(new LedgerRow(
                local, tx.TxType,
                $"{sign}{ScaledMath.FormatQuantity(tx.QuantityDeltaMilli, unit)}",
                ScaledMath.FormatQuantity(tx.BalanceAfterMilli, unit),
                tx.BatchNumber ?? "—",
                tx.Reason ?? "—"));
        }
    }

    [RelayCommand]
    public void StartNewMedicine()
    {
        IsEditing = false;
        EditingId = null;
        Sku = "";
        GenericName = "";
        BrandName = "";
        Category = "";
        StrengthForm = "";
        Manufacturer = "";
        UnitCost = 0;
        UnitPrice = 0;
        BaseUnit = "TABLET";
        PackUnit = "";
        PackSize = 0;
        PricesPerPack = false;
        LowThreshold = 20;
        CriticalThreshold = 5;
        OpeningStock = 0;
        OnPropertyChanged(nameof(IsCreatingNew));
        CloseAllPanels();
        IsEditorOpen = true;
    }

    [RelayCommand]
    public async Task StartEditMedicineAsync()
    {
        if (SelectedMedicine == null) return;
        var res = await _inventory.GetByIdAsync(SelectedMedicine.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        var m = res.Value!;
        IsEditing = true;
        EditingId = m.Id;
        Sku = m.Sku;
        GenericName = m.GenericName;
        BrandName = m.BrandName ?? "";
        Category = m.Category ?? "";
        StrengthForm = m.StrengthForm ?? "";
        Manufacturer = m.Manufacturer ?? "";
        UnitCost = m.UnitCostMinor.HasValue ? ScaledMath.FromMinorUnits(m.UnitCostMinor.Value) : 0;
        UnitPrice = m.UnitPriceMinor.HasValue ? ScaledMath.FromMinorUnits(m.UnitPriceMinor.Value) : 0;
        BaseUnit = m.BaseUnit;
        PackUnit = m.PackUnit ?? "";
        PackSize = m.PackSizeMilli.HasValue ? ScaledMath.FromMilliUnits(m.PackSizeMilli.Value) : 0;
        PricesPerPack = false;
        LowThreshold = ScaledMath.FromMilliUnits(m.LowThresholdMilli);
        CriticalThreshold = ScaledMath.FromMilliUnits(m.CriticalThresholdMilli);
        OpeningStock = 0;
        OnPropertyChanged(nameof(IsCreatingNew));
        CloseAllPanels();
        IsEditorOpen = true;
    }

    [RelayCommand]
    public void CancelEditor() => IsEditorOpen = false;

    [RelayCommand]
    public async Task SaveMedicineAsync()
    {
        var effectiveUnitCost = UnitCost > 0
            ? (PricesPerPack && HasPackConfig ? Math.Round(UnitCost / PackSize, 2, MidpointRounding.AwayFromZero) : UnitCost)
            : (decimal?)null;
        var effectiveUnitPrice = UnitPrice > 0
            ? (PricesPerPack && HasPackConfig ? Math.Round(UnitPrice / PackSize, 2, MidpointRounding.AwayFromZero) : UnitPrice)
            : (decimal?)null;

        var cmd = new MedicineUpsertCommand(
            Sku.Trim(), GenericName.Trim(),
            string.IsNullOrWhiteSpace(BrandName) ? null : BrandName.Trim(),
            string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
            string.IsNullOrWhiteSpace(StrengthForm) ? null : StrengthForm.Trim(),
            string.IsNullOrWhiteSpace(Manufacturer) ? null : Manufacturer.Trim(),
            effectiveUnitCost,
            effectiveUnitPrice,
            BaseUnit,
            string.IsNullOrWhiteSpace(PackUnit) ? null : PackUnit,
            string.IsNullOrWhiteSpace(PackUnit) ? null : PackSize,
            LowThreshold,
            CriticalThreshold);

        var res = IsEditing && EditingId.HasValue
            ? await _inventory.UpdateAsync(EditingId.Value, cmd)
            : await _inventory.CreateAsync(cmd);

        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }

        if (!IsEditing && OpeningStock > 0)
        {
            var restock = await _inventory.RestockAsync(res.Value!.Id, new RestockCommand(OpeningStock, BaseUnit, null, null, "Opening stock"));
            if (!restock.IsSuccess)
            {
                SetError($"Saved medicine '{res.Value.GenericName}', but opening stock failed: {restock.Error!.Message}");
                IsEditorOpen = false;
                await LoadAsync();
                return;
            }
            SetInfo($"Saved medicine {res.Value.GenericName} with opening stock of {OpeningStock:0.###} {BaseUnit}.");
        }
        else
        {
            SetInfo($"Saved medicine {res.Value!.GenericName}.");
        }

        IsEditorOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    public void OpenRestock()
    {
        if (SelectedMedicine == null) return;
        RestockQty = 10;
        RestockUnit = SelectedMedicine.BaseUnit;
        BatchNumber = "";
        ExpiryDateValue = null;
        RestockReason = "";
        CloseAllPanels();
        IsRestockOpen = true;
    }

    [RelayCommand]
    public void CloseRestock() => IsRestockOpen = false;

    [RelayCommand]
    public async Task ConfirmRestockAsync()
    {
        if (SelectedMedicine == null) return;
        var targetId = SelectedMedicine.Id;
        var targetName = SelectedMedicine.Name;
        var res = await _inventory.RestockAsync(targetId, new RestockCommand(
            RestockQty, RestockUnit,
            string.IsNullOrWhiteSpace(BatchNumber) ? null : BatchNumber.Trim(),
            ExpiryDateValue?.ToString("yyyy-MM-dd"),
            string.IsNullOrWhiteSpace(RestockReason) ? null : RestockReason.Trim()));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        IsRestockOpen = false;
        SetInfo($"Restocked {targetName}.");
        await LoadAsync();
        await LoadLedgerAsync(targetId);
    }

    [RelayCommand]
    public void OpenAdjust()
    {
        if (SelectedMedicine == null) return;
        AdjustTxType = "MANUAL_ADJUSTMENT_OUT";
        AdjustQty = 1;
        AdjustReason = "";
        CloseAllPanels();
        IsAdjustOpen = true;
    }

    [RelayCommand]
    public void CloseAdjust() => IsAdjustOpen = false;

    [RelayCommand]
    public async Task ConfirmAdjustAsync()
    {
        if (SelectedMedicine == null) return;
        var targetId = SelectedMedicine.Id;
        var targetName = SelectedMedicine.Name;
        var res = await _inventory.AdjustStockAsync(targetId, new AdjustStockCommand(AdjustTxType, AdjustQty, AdjustReason.Trim()));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        IsAdjustOpen = false;
        SetInfo($"Adjusted stock for {targetName}.");
        await LoadAsync();
        await LoadLedgerAsync(targetId);
    }

    [RelayCommand]
    public async Task ToggleArchiveAsync()
    {
        if (SelectedMedicine == null) return;
        var med = SelectedMedicine;
        if (med.IsActive)
        {
            var ok = await ConfirmAsync(
                "Archive Medicine?",
                $"Archive '{med.Name}' ({med.Sku})? It will be hidden from consultation stock pickers and default searches until restored.",
                confirmLabel: "Archive Medicine",
                cancelLabel: "Keep Active");
            if (!ok) return;
        }
        var res = await _inventory.SetActiveAsync(med.Id, !med.IsActive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo(med.IsActive ? "Medicine archived." : "Medicine restored.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task BrowseCsvAsync()
    {
        var path = await _dialogs.PickOpenFileAsync("Select Medicine CSV", "CSV Files", "*.csv");
        if (!string.IsNullOrWhiteSpace(path)) CsvImportPath = path;
    }

    [RelayCommand]
    public async Task ImportCsvAsync()
    {
        if (string.IsNullOrWhiteSpace(CsvImportPath)) { SetError("Enter a CSV file path to import."); return; }
        var res = await _inventory.ImportMedicinesCsvAsync(CsvImportPath.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"CSV import complete: {res.Value!.ImportedCount} imported, {res.Value.SkippedCount} skipped.");
        await LoadAsync();
    }
}
