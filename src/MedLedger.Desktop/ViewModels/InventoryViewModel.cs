using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record MedicineRow(Guid Id, string Sku, string Name, string BaseUnit, string BalanceText, string PriceText, string Status, string DisplayStatus, bool IsActive);
public sealed record LedgerRow(
    Guid Id,
    string CreatedAtLocal,
    string TxType,
    string DeltaText,
    string BalanceAfterText,
    string Batch,
    string Reason,
    string? PaymentStatus,
    string? PaymentMode,
    decimal? TotalCost,
    string? CostText,
    string? SupplierName,
    string? SupplierPhone,
    string? SupplierLine)
{
    public bool IsRestock => TxType == "RESTOCK_IN";
    public string DisplayTxType => TxType switch
    {
        "RESTOCK_IN" => "Restocked",
        "DISPENSED_OUT" => "Given to Patient",
        "RETURN_REVERSAL" => "Returned to Stock",
        "MANUAL_ADJUSTMENT_IN" => "Adjusted (+)",
        "MANUAL_ADJUSTMENT_OUT" => "Adjusted (−)",
        _ => TxType.Replace('_', ' ')
    };
    public bool HasPaymentStatus => !string.IsNullOrWhiteSpace(PaymentStatus);
    public bool CanMarkPaid => PaymentStatus == "UNPAID";
    public bool HasSupplierLine => !string.IsNullOrWhiteSpace(SupplierLine);
    public bool HasCostText => !string.IsNullOrWhiteSpace(CostText);
}

public partial class InventoryViewModel : ViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IFileDialogService _dialogs;

    private CancellationTokenSource? _searchCts;
    private int _loadVersion;

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _statusFilter = "ALL";
    [ObservableProperty] private bool _includeInactive;
    [ObservableProperty] private string _sortMode = "Added Order";
    public string[] SortOptions { get; } = ["Added Order", "Name A–Z"];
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
    public bool IsLedgerVisible => !IsEditorOpen && !IsRestockOpen && !IsAdjustOpen && !IsEditRestockOpen;
    public bool HasSelectedMedicine => SelectedMedicine != null;
    public string ArchiveActionLabel => SelectedMedicine?.IsActive == false ? "Restore" : "Archive";
    public bool IsLedgerEmptyPrompt => IsLedgerVisible && SelectedMedicine == null;

    [ObservableProperty] private int _totalMedicines;
    [ObservableProperty] private int _inStockCount;
    [ObservableProperty] private int _lowOrCriticalCount;
    [ObservableProperty] private int _outOfStockCount;
    public string LowSummaryColor => LowOrCriticalCount > 0 ? ThemeManager.Pick("#9A3412", "#FDBA74") : ThemeManager.Pick("#64748B", "#8CA1A4");
    public string OutSummaryColor => OutOfStockCount > 0 ? ThemeManager.Pick("#991B1B", "#FCA5A5") : ThemeManager.Pick("#64748B", "#8CA1A4");
    public string CountSummary => TotalMedicines == 1 ? "1 medicine" : $"{TotalMedicines} medicines";
    public bool HasMedicines => Medicines.Count > 0;
    partial void OnLowOrCriticalCountChanged(int value) => OnPropertyChanged(nameof(LowSummaryColor));
    partial void OnOutOfStockCountChanged(int value) => OnPropertyChanged(nameof(OutSummaryColor));
    partial void OnTotalMedicinesChanged(int value) => OnPropertyChanged(nameof(CountSummary));
    public bool HasPackConfig => !string.IsNullOrWhiteSpace(PackUnit) && PackSize > 0;
    public string PerUnitPriceHint => HasPackConfig && PricesPerPack
        ? $"→ Saved per {BaseUnit}: Cost {UnitCost / PackSize:0.00}  |  Selling {UnitPrice / PackSize:0.00}"
        : $"Prices are per 1 {BaseUnit}.";
    public string OpeningStockUnit => HasPackConfig && PricesPerPack ? PackUnit : BaseUnit;
    public string OpeningStockLabel => $"Opening Stock (optional, in {OpeningStockUnit})";
    public string OpeningStockHint => HasPackConfig && PricesPerPack && OpeningStock > 0
        ? $"→ {OpeningStock * PackSize:0.###} {BaseUnit}(s) added to stock"
        : "";
    public bool HasOpeningStockHint => HasPackConfig && PricesPerPack && OpeningStock > 0;

    // Restock / Adjust
    private Medicine? _restockMedicine;
    [ObservableProperty] private bool _isRestockOpen;
    [ObservableProperty] private decimal _restockQty = 10;
    [ObservableProperty] private string _restockUnit = "TABLET";
    [ObservableProperty] private decimal _restockTotalCost;
    [ObservableProperty] private string _restockPaymentStatus = "PAID";
    [ObservableProperty] private string _restockPaymentMode = "CASH";
    [ObservableProperty] private string _supplierName = "";
    [ObservableProperty] private string _supplierPhone = "";
    [ObservableProperty] private string _batchNumber = "";
    [ObservableProperty] private DateTime? _expiryDateValue;
    [ObservableProperty] private string _restockReason = "";
    [ObservableProperty] private bool _onlyUnpaidRestocks;

    public bool IsRestockPaid => RestockPaymentStatus == "PAID";

    [ObservableProperty] private bool _isEditRestockOpen;
    [ObservableProperty] private Guid? _editingRestockId;

    [ObservableProperty] private bool _isAdjustOpen;
    [ObservableProperty] private string _adjustTxType = "MANUAL_ADJUSTMENT_OUT";
    [ObservableProperty] private decimal _adjustQty = 1;
    [ObservableProperty] private string _adjustReason = "";

    public string[] StatusFilters { get; } = ["ALL", "IN_STOCK", "LOW_OR_CRITICAL", "LOW_STOCK", "CRITICAL", "OUT_OF_STOCK"];
    public string[] UnitOptions { get; } = DomainConstants.ValidUnits;
    public string[] PackUnitOptions { get; } = ["", .. DomainConstants.ValidUnits];
    public string[] AdjustTypes { get; } = ["MANUAL_ADJUSTMENT_IN", "MANUAL_ADJUSTMENT_OUT", "EXPIRED_WRITE_OFF"];
    public string[] PaymentStatuses { get; } = ["PAID", "UNPAID"];
    public string[] PaymentModes { get; } = DomainConstants.ValidPaymentModes;

    public ObservableCollection<MedicineRow> Medicines { get; } = [];
    public ObservableCollection<LedgerRow> Ledger { get; } = [];
    public ObservableCollection<SupplierOption> SupplierOptions { get; } = [];

    public InventoryViewModel(IInventoryService inventory, IFileDialogService dialogs)
    {
        _inventory = inventory;
        _dialogs = dialogs;
    }

    partial void OnSearchQueryChanged(string value)
    {
        var oldCts = _searchCts;
        _searchCts = new CancellationTokenSource();
        oldCts?.Cancel();
        oldCts?.Dispose();
        var token = _searchCts.Token;
        _ = DebouncedSearchAsync(token);
    }

    private async Task DebouncedSearchAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(150, ct);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }

    partial void OnStatusFilterChanged(string value) => _ = LoadAsync();
    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();
    partial void OnSortModeChanged(string value) => _ = LoadAsync();
    partial void OnPackUnitChanged(string value) => NotifyPriceHints();
    partial void OnPackSizeChanged(decimal value) => NotifyPriceHints();
    partial void OnPricesPerPackChanged(bool value) => NotifyPriceHints();
    partial void OnUnitCostChanged(decimal value) => NotifyPriceHints();
    partial void OnUnitPriceChanged(decimal value) => NotifyPriceHints();
    partial void OnBaseUnitChanged(string value) => NotifyPriceHints();

    partial void OnIsEditorOpenChanged(bool value) { OnPropertyChanged(nameof(IsLedgerVisible)); OnPropertyChanged(nameof(IsLedgerEmptyPrompt)); }
    partial void OnIsRestockOpenChanged(bool value) { OnPropertyChanged(nameof(IsLedgerVisible)); OnPropertyChanged(nameof(IsLedgerEmptyPrompt)); }
    partial void OnIsAdjustOpenChanged(bool value) { OnPropertyChanged(nameof(IsLedgerVisible)); OnPropertyChanged(nameof(IsLedgerEmptyPrompt)); }
    partial void OnIsEditRestockOpenChanged(bool value) { OnPropertyChanged(nameof(IsLedgerVisible)); OnPropertyChanged(nameof(IsLedgerEmptyPrompt)); }
    partial void OnOpeningStockChanged(decimal value)
    {
        OnPropertyChanged(nameof(OpeningStockHint));
        OnPropertyChanged(nameof(HasOpeningStockHint));
        RecalculateOpeningStockCost();
    }
    partial void OnRestockPaymentStatusChanged(string value) => OnPropertyChanged(nameof(IsRestockPaid));
    partial void OnRestockQtyChanged(decimal value) => RecalculateRestockCost();
    partial void OnRestockUnitChanged(string value) => RecalculateRestockCost();
    partial void OnOnlyUnpaidRestocksChanged(bool value)
    {
        if (SelectedMedicine != null) _ = LoadLedgerAsync(SelectedMedicine.Id);
    }
    partial void OnSupplierNameChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var match = SupplierOptions.FirstOrDefault(s => string.Equals(s.Name, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is not null && !string.IsNullOrWhiteSpace(match.Phone))
            SupplierPhone = match.Phone;
    }

    private async Task LoadSuppliersAsync()
    {
        var suppliers = await _inventory.GetSuppliersAsync();
        SupplierOptions.Clear();
        foreach (var s in suppliers) SupplierOptions.Add(s);
    }

    private void RecalculateRestockCost()
    {
        if (_restockMedicine?.UnitCostMinor is not long unitCostMinor || unitCostMinor <= 0 || RestockQty <= 0)
            return;

        decimal baseQty = RestockQty;
        if (!string.IsNullOrWhiteSpace(_restockMedicine.PackUnit)
            && _restockMedicine.PackSizeMilli is long packSizeMilli && packSizeMilli > 0
            && string.Equals(RestockUnit, _restockMedicine.PackUnit, StringComparison.OrdinalIgnoreCase))
        {
            baseQty = RestockQty * ScaledMath.FromMilliUnits(packSizeMilli);
        }

        RestockTotalCost = Math.Round(baseQty * ScaledMath.FromMinorUnits(unitCostMinor), 2, MidpointRounding.AwayFromZero);
    }

    private void CloseAllPanels()
    {
        IsEditorOpen = false;
        IsRestockOpen = false;
        IsAdjustOpen = false;
        IsEditRestockOpen = false;
    }

    private void RecalculateOpeningStockCost()
    {
        if (!IsEditorOpen || IsEditing || OpeningStock <= 0 || UnitCost <= 0) return;
        // When PricesPerPack is checked, OpeningStock and UnitCost are both in PackUnit.
        RestockTotalCost = Math.Round(OpeningStock * UnitCost, 2, MidpointRounding.AwayFromZero);
    }

    private void NotifyPriceHints()
    {
        OnPropertyChanged(nameof(HasPackConfig));
        OnPropertyChanged(nameof(PerUnitPriceHint));
        OnPropertyChanged(nameof(OpeningStockUnit));
        OnPropertyChanged(nameof(OpeningStockLabel));
        OnPropertyChanged(nameof(OpeningStockHint));
        OnPropertyChanged(nameof(HasOpeningStockHint));
        RecalculateOpeningStockCost();
    }
    public void ShowLedger() => CloseAllPanels();

    partial void OnSelectedMedicineChanged(MedicineRow? value)
    {
        OnPropertyChanged(nameof(HasSelectedMedicine));
        OnPropertyChanged(nameof(ArchiveActionLabel));
        OnPropertyChanged(nameof(IsLedgerEmptyPrompt));
        if (value != null)
        {
            CloseAllPanels();
            _ = LoadLedgerAsync(value.Id);
        }
        else
        {
            Ledger.Clear();
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        try
        {
            var prevId = SelectedMedicine?.Id;
            var filter = StatusFilter == "ALL" ? null : StatusFilter;
            var meds = await _inventory.SearchMedicinesAsync(SearchQuery, filter, IncludeInactive);
            if (version != _loadVersion)
                return;

            var orderedMeds = SortMode == "Name A–Z"
                ? meds.OrderBy(m => m.GenericName, StringComparer.OrdinalIgnoreCase).ToList()
                : meds.OrderBy(m => m.CreatedAt).ThenBy(m => m.GenericName, StringComparer.OrdinalIgnoreCase).ToList();

            Medicines.Clear();
            var inStock = 0;
            var lowCrit = 0;
            var outStock = 0;
            foreach (var m in orderedMeds)
            {
                var st = StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli);
                if (st == StockStatus.InStock) inStock++;
                else if (st is StockStatus.LowStock or StockStatus.Critical) lowCrit++;
                else if (st == StockStatus.OutOfStock) outStock++;

                Medicines.Add(new MedicineRow(
                    m.Id, m.Sku,
                    string.IsNullOrWhiteSpace(m.BrandName) ? m.GenericName : $"{m.GenericName} ({m.BrandName})",
                    m.BaseUnit,
                    ScaledMath.FormatQuantity(m.CurrentQuantityMilli, m.BaseUnit),
                    m.UnitPriceMinor.HasValue ? ScaledMath.FormatMoney(m.UnitPriceMinor.Value, "INR") : "—",
                    st,
                    StockStatus.ToDisplayLabel(st),
                    m.IsActive));
            }

            TotalMedicines = Medicines.Count;
            InStockCount = inStock;
            LowOrCriticalCount = lowCrit;
            OutOfStockCount = outStock;
            OnPropertyChanged(nameof(HasMedicines));

            if (prevId.HasValue)
                SelectedMedicine = Medicines.FirstOrDefault(m => m.Id == prevId.Value);

            await LoadSuppliersAsync();
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading medicine stock"));
        }
    }

    private async Task LoadLedgerAsync(Guid medicineId)
    {
        Ledger.Clear();
        var unit = SelectedMedicine?.BaseUnit ?? "UNIT";
        var page = await _inventory.GetLedgerAsync(medicineId, 1, 50, OnlyUnpaidRestocks);
        foreach (var tx in page.Items)
        {
            var local = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(tx.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt");
            var sign = tx.QuantityDeltaMilli >= 0 ? "+" : "";
            var costText = tx.TotalCostMinor.HasValue
                ? ScaledMath.FormatMoney(tx.TotalCostMinor.Value, "INR") + (tx.PaymentStatus == "PAID" && !string.IsNullOrWhiteSpace(tx.PaymentMode) ? $" ({tx.PaymentMode})" : "")
                : null;
            var supplierParts = new[] { tx.SupplierName, tx.SupplierPhone }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            var supplierLine = supplierParts.Length > 0 ? $"Supplier: {string.Join(" • ", supplierParts)}" : null;
            Ledger.Add(new LedgerRow(
                tx.Id,
                local, tx.TxType,
                $"{sign}{ScaledMath.FormatQuantity(tx.QuantityDeltaMilli, unit)}",
                ScaledMath.FormatQuantity(tx.BalanceAfterMilli, unit),
                tx.BatchNumber ?? "—",
                tx.Reason ?? "—",
                tx.PaymentStatus,
                tx.PaymentMode,
                tx.TotalCostMinor.HasValue ? ScaledMath.FromMinorUnits(tx.TotalCostMinor.Value) : null,
                costText,
                tx.SupplierName,
                tx.SupplierPhone,
                supplierLine));
        }
    }

    [RelayCommand]
    public void FilterByStatus(string status)
    {
        StatusFilter = string.IsNullOrWhiteSpace(status) ? "ALL" : status;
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
        RestockTotalCost = 0;
        RestockPaymentStatus = "PAID";
        RestockPaymentMode = "CASH";
        SupplierName = "";
        SupplierPhone = "";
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
        RestockTotalCost = 0;
        RestockPaymentStatus = "PAID";
        RestockPaymentMode = "CASH";
        SupplierName = "";
        SupplierPhone = "";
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
            var openingUnit = OpeningStockUnit;
            var restock = await _inventory.RestockAsync(res.Value!.Id, new RestockCommand(
                OpeningStock, openingUnit, null, null, "Opening stock",
                RestockTotalCost,
                string.IsNullOrWhiteSpace(SupplierName) ? null : SupplierName.Trim(),
                string.IsNullOrWhiteSpace(SupplierPhone) ? null : SupplierPhone.Trim(),
                RestockPaymentStatus,
                RestockPaymentStatus == "PAID" ? RestockPaymentMode : null));
            if (!restock.IsSuccess)
            {
                SetError($"Saved medicine '{res.Value.GenericName}', but opening stock failed: {restock.Error!.Message}");
                IsEditorOpen = false;
                await LoadAsync();
                return;
            }
            SetInfo($"Saved medicine {res.Value.GenericName} with opening stock of {OpeningStock:0.###} {openingUnit}.");
        }
        else
        {
            SetInfo($"Saved medicine {res.Value!.GenericName}.");
        }

        IsEditorOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task OpenRestockAsync()
    {
        if (SelectedMedicine == null) return;
        var res = await _inventory.GetByIdAsync(SelectedMedicine.Id);
        _restockMedicine = res.IsSuccess ? res.Value : null;
        RestockQty = 10;
        RestockUnit = SelectedMedicine.BaseUnit;
        RestockTotalCost = 0;
        RecalculateRestockCost();
        RestockPaymentStatus = "PAID";
        RestockPaymentMode = "CASH";
        SupplierName = "";
        SupplierPhone = "";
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
            ExpiryDateValue?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(RestockReason) ? null : RestockReason.Trim(),
            RestockTotalCost,
            string.IsNullOrWhiteSpace(SupplierName) ? null : SupplierName.Trim(),
            string.IsNullOrWhiteSpace(SupplierPhone) ? null : SupplierPhone.Trim(),
            RestockPaymentStatus,
            RestockPaymentStatus == "PAID" ? RestockPaymentMode : null));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        IsRestockOpen = false;
        SetInfo($"Restocked {targetName} ({RestockPaymentStatus}).");
        await LoadAsync();
        await LoadLedgerAsync(targetId);
    }

    [RelayCommand]
    public async Task MarkRestockPaidAsync(LedgerRow row)
    {
        if (SelectedMedicine == null) return;
        var amount = row.HasCostText ? row.CostText : "this restock";
        var supplier = !string.IsNullOrWhiteSpace(row.SupplierName) ? $" to {row.SupplierName}" : "";
        var mode = await ConfirmChoiceAsync(
            "Mark Restock Paid?",
            $"Choose how {amount}{supplier} was paid. This moves it into Stock Spend (Paid) in Analytics.",
            choiceLabel: "Payment Mode",
            choices: PaymentModes,
            defaultChoice: "CASH",
            confirmLabel: "Mark Paid",
            cancelLabel: "Cancel",
            isDanger: false);
        if (string.IsNullOrWhiteSpace(mode)) return;

        var res = await _inventory.MarkRestockPaidAsync(row.Id, mode);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Marked restock paid via {mode}.");
        await LoadLedgerAsync(SelectedMedicine.Id);
    }

    [RelayCommand]
    public void OpenEditRestock(LedgerRow row)
    {
        if (!row.IsRestock) return;
        EditingRestockId = row.Id;
        RestockTotalCost = row.TotalCost ?? 0m;
        RestockPaymentStatus = string.IsNullOrWhiteSpace(row.PaymentStatus) ? "PAID" : row.PaymentStatus;
        RestockPaymentMode = string.IsNullOrWhiteSpace(row.PaymentMode) ? "CASH" : row.PaymentMode;
        SupplierName = row.SupplierName ?? "";
        SupplierPhone = row.SupplierPhone ?? "";
        CloseAllPanels();
        IsEditRestockOpen = true;
    }

    [RelayCommand]
    public void CancelEditRestock() => IsEditRestockOpen = false;

    [RelayCommand]
    public async Task SaveEditRestockAsync()
    {
        if (!EditingRestockId.HasValue || SelectedMedicine == null) return;
        var res = await _inventory.UpdateRestockDetailsAsync(EditingRestockId.Value, new UpdateRestockDetailsCommand(
            RestockTotalCost,
            string.IsNullOrWhiteSpace(SupplierName) ? null : SupplierName.Trim(),
            string.IsNullOrWhiteSpace(SupplierPhone) ? null : SupplierPhone.Trim(),
            RestockPaymentStatus,
            RestockPaymentStatus == "PAID" ? RestockPaymentMode : null));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        IsEditRestockOpen = false;
        SetInfo("Updated restock supplier & payment details.");
        await LoadSuppliersAsync();
        await LoadLedgerAsync(SelectedMedicine.Id);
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
    public async Task DeleteMedicineAsync()
    {
        if (SelectedMedicine == null) return;
        var med = SelectedMedicine;
        var ok = await ConfirmAsync(
            "Delete Medicine?",
            $"Permanently delete '{med.Name}' ({med.Sku})? Only medicines with no prescription or ledger history can be deleted.",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _inventory.DeleteMedicineAsync(med.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SelectedMedicine = null;
        SetInfo($"Deleted medicine '{med.Name}'.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task DeleteRestockAsync(LedgerRow row)
    {
        if (SelectedMedicine == null) return;
        var medId = SelectedMedicine.Id;
        var ok = await ConfirmAsync(
            "Delete Stock-In Entry?",
            $"Permanently remove this RESTOCK_IN ({row.DeltaText}) from {SelectedMedicine.Name}? Subsequent balances will be recalculated.",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _inventory.DeleteRestockAsync(row.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo("Deleted stock-in entry and recalculated balance.");
        await LoadAsync();
        await LoadLedgerAsync(medId);
    }

    [RelayCommand]
    public async Task ExportMedicinesCsvAsync()
    {
        var suggested = $"MedLedger_Medicines_{DateTime.Now:yyyyMMdd}.xlsx";
        var dest = await _dialogs.PickSaveFileAsync("Export Medicines to Excel", suggested, "xlsx", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _inventory.ExportMedicinesCsvAsync(dest, includeInactive: IncludeInactive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported {res.Value} medicine(s) to {Path.GetFileName(dest)}.");
        DesktopShell.OpenUrlOrFile(dest);
    }

    [RelayCommand]
    public async Task ImportMedicinesCsvAsync()
    {
        var src = await _dialogs.PickOpenFileAsync("Import Medicines from Excel", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(src)) return;

        var res = await _inventory.ImportMedicinesCsvAsync(src);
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
        => SampleCsvPreviewHandler?.Invoke(SampleCsvHelper.MedicinesPreview);
}
