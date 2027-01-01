using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record SupplierRow(
    Guid Id,
    string Name,
    string PhoneText,
    string GstText,
    int RestockCount,
    string PaidText,
    string UnpaidText,
    bool HasUnpaid,
    bool IsActive)
{
    public string Initials
    {
        get
        {
            var parts = (Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }
    }
    public string StatusBadgeText => !IsActive ? "Archived" : (HasUnpaid ? $"Due {UnpaidText}" : (RestockCount > 0 ? "Settled" : "New"));
    public string StatusBadgeKey => !IsActive ? "ARCHIVED" : (HasUnpaid ? "UNPAID" : (RestockCount > 0 ? "SETTLED" : "NEW"));
    public string StatusBadgeBg => !IsActive
        ? ThemeManager.Pick("#F1F5F9", "#1E293B")
        : (HasUnpaid ? ThemeManager.Pick("#FFEDD5", "#431407")
            : (RestockCount > 0 ? ThemeManager.Pick("#DCFCE7", "#052E16") : ThemeManager.Pick("#E0F2FE", "#082F49")));
    public string StatusBadgeFg => !IsActive
        ? ThemeManager.Pick("#475569", "#CBD5E1")
        : (HasUnpaid ? ThemeManager.Pick("#9A3412", "#FDBA74")
            : (RestockCount > 0 ? ThemeManager.Pick("#166534", "#4ADE80") : ThemeManager.Pick("#075985", "#7DD3FC")));
}

public sealed record SupplierTxRow(
    Guid Id,
    string DateLocal,
    string MedicineName,
    string QtyText,
    string CostText,
    string? PaymentStatus)
{
    public bool HasPaymentStatus => !string.IsNullOrWhiteSpace(PaymentStatus);
    public bool CanMarkPaid => PaymentStatus == "UNPAID";
}

public partial class SuppliersViewModel : ViewModelBase
{
    private readonly ISupplierService _suppliers;
    private readonly IInventoryService _inventory;
    private readonly IFileDialogService _dialogs;

    private CancellationTokenSource? _searchCts;
    private int _loadVersion;

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private bool _includeInactive;
    [ObservableProperty] private bool _onlyUnpaidTxs;
    [ObservableProperty] private string _sortMode = "Name A–Z";
    public string[] SortOptions { get; } = ["Name A–Z", "Added Order"];
    [ObservableProperty] private SupplierRow? _selectedSupplier;
    [ObservableProperty] private bool _isEditorOpen;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private Guid? _editingId;

    // Editor fields
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _gstNumber = "";
    [ObservableProperty] private string _notes = "";

    public bool IsDetailVisible => !IsEditorOpen && SelectedSupplier != null;
    public bool IsEmptyStateVisible => !IsEditorOpen && SelectedSupplier == null;
    public string EditorTitle => IsEditing ? "Edit Supplier" : "New Supplier";
    public string[] PaymentModes { get; } = DomainConstants.ValidPaymentModes;

    [ObservableProperty] private int _totalSuppliers;
    [ObservableProperty] private int _totalOrders;
    [ObservableProperty] private string _totalPaidText = "₹0.00";
    [ObservableProperty] private string _totalUnpaidText = "₹0.00";
    [ObservableProperty] private bool _hasAnyUnpaid;
    public string UnpaidSummaryColor => HasAnyUnpaid ? ThemeManager.Pick("#9A3412", "#FDBA74") : ThemeManager.Pick("#64748B", "#8CA1A4");
    public string CountSummary => TotalSuppliers == 1 ? "1 supplier" : $"{TotalSuppliers} suppliers";
    public bool HasSuppliers => Suppliers.Count > 0;

    public ObservableCollection<SupplierRow> Suppliers { get; } = [];
    public ObservableCollection<SupplierTxRow> Transactions { get; } = [];

    public SuppliersViewModel(ISupplierService suppliers, IInventoryService inventory, IFileDialogService dialogs)
    {
        _suppliers = suppliers;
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

    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();
    partial void OnOnlyUnpaidTxsChanged(bool value)
    {
        if (SelectedSupplier != null) _ = LoadTransactionsAsync(SelectedSupplier.Id);
    }
    partial void OnIsEditorOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDetailVisible));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }
    partial void OnIsEditingChanged(bool value) => OnPropertyChanged(nameof(EditorTitle));
    partial void OnHasAnyUnpaidChanged(bool value) => OnPropertyChanged(nameof(UnpaidSummaryColor));
    partial void OnTotalSuppliersChanged(int value) => OnPropertyChanged(nameof(CountSummary));
    partial void OnSortModeChanged(string value) => _ = LoadAsync();
    public string ArchiveActionLabel => SelectedSupplier?.IsActive == false ? "Restore" : "Archive";
    partial void OnSelectedSupplierChanged(SupplierRow? value)
    {
        IsEditorOpen = false;
        OnPropertyChanged(nameof(IsDetailVisible));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(ArchiveActionLabel));
        if (value != null) _ = LoadTransactionsAsync(value.Id);
        else Transactions.Clear();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        try
        {
            var prevId = SelectedSupplier?.Id;
            var list = await _suppliers.SearchAsync(SearchQuery, IncludeInactive);
            if (version != _loadVersion)
                return;

            var orderedSuppliers = SortMode == "Added Order"
                ? list.OrderBy(s => s.Supplier.CreatedAt).ThenBy(s => s.Supplier.Name, StringComparer.OrdinalIgnoreCase).ToList()
                : list.OrderBy(s => s.Supplier.Name, StringComparer.OrdinalIgnoreCase).ToList();

            Suppliers.Clear();
            var sumOrders = 0;
            decimal sumPaid = 0m;
            decimal sumUnpaid = 0m;
            foreach (var s in orderedSuppliers)
            {
                sumOrders += s.RestockCount;
                sumPaid += s.TotalPaid;
                sumUnpaid += s.TotalUnpaid;
                Suppliers.Add(new SupplierRow(
                    s.Supplier.Id,
                    s.Supplier.Name,
                    string.IsNullOrWhiteSpace(s.Supplier.Phone) ? "—" : s.Supplier.Phone,
                    string.IsNullOrWhiteSpace(s.Supplier.GstNumber) ? "—" : s.Supplier.GstNumber,
                    s.RestockCount,
                    $"₹{s.TotalPaid:N2}",
                    $"₹{s.TotalUnpaid:N2}",
                    s.TotalUnpaid > 0m,
                    s.Supplier.IsActive));
            }

            TotalSuppliers = list.Count;
            TotalOrders = sumOrders;
            TotalPaidText = $"₹{sumPaid:N2}";
            TotalUnpaidText = $"₹{sumUnpaid:N2}";
            HasAnyUnpaid = sumUnpaid > 0m;
            OnPropertyChanged(nameof(HasSuppliers));

            if (prevId.HasValue)
                SelectedSupplier = Suppliers.FirstOrDefault(x => x.Id == prevId.Value);
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading suppliers"));
        }
    }

    private async Task LoadTransactionsAsync(Guid supplierId)
    {
        Transactions.Clear();
        var items = await _suppliers.GetTransactionsAsync(supplierId, OnlyUnpaidTxs);
        foreach (var tx in items)
        {
            var local = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(tx.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt");
            var unit = tx.Medicine?.BaseUnit ?? "UNIT";
            var medName = tx.Medicine is null ? "Medicine" : (string.IsNullOrWhiteSpace(tx.Medicine.BrandName) ? tx.Medicine.GenericName : $"{tx.Medicine.GenericName} ({tx.Medicine.BrandName})");
            var cost = tx.TotalCostMinor.HasValue ? ScaledMath.FormatMoney(tx.TotalCostMinor.Value, "INR") : "—";
            Transactions.Add(new SupplierTxRow(
                tx.Id,
                local,
                medName,
                ScaledMath.FormatQuantity(tx.QuantityDeltaMilli, unit),
                cost,
                tx.PaymentStatus));
        }
    }

    [RelayCommand]
    public void StartNewSupplier()
    {
        IsEditing = false;
        EditingId = null;
        Name = "";
        Phone = "";
        Address = "";
        GstNumber = "";
        Notes = "";
        IsEditorOpen = true;
    }

    [RelayCommand]
    public async Task StartEditSupplierAsync()
    {
        if (SelectedSupplier == null) return;
        var res = await _suppliers.GetByIdAsync(SelectedSupplier.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        var s = res.Value!;
        IsEditing = true;
        EditingId = s.Id;
        Name = s.Name;
        Phone = s.Phone ?? "";
        Address = s.Address ?? "";
        GstNumber = s.GstNumber ?? "";
        Notes = s.Notes ?? "";
        IsEditorOpen = true;
    }

    [RelayCommand]
    public void CancelEditor() => IsEditorOpen = false;

    [RelayCommand]
    public async Task SaveSupplierAsync()
    {
        var cmd = new SupplierUpsertCommand(
            Name.Trim(),
            string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
            string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
            string.IsNullOrWhiteSpace(GstNumber) ? null : GstNumber.Trim(),
            string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim());

        var res = IsEditing && EditingId.HasValue
            ? await _suppliers.UpdateAsync(EditingId.Value, cmd)
            : await _suppliers.CreateAsync(cmd);

        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        IsEditorOpen = false;
        SetInfo($"Saved supplier '{res.Value!.Name}'.");
        await LoadAsync();
        SelectedSupplier = Suppliers.FirstOrDefault(x => x.Id == res.Value.Id);
    }

    [RelayCommand]
    public async Task ToggleArchiveAsync()
    {
        if (SelectedSupplier == null) return;
        var s = SelectedSupplier;
        if (s.IsActive)
        {
            var ok = await ConfirmAsync(
                "Archive Supplier?",
                $"Archive '{s.Name}'? Past restock records stay intact, and it will be hidden from stock-in autocomplete until restored.",
                confirmLabel: "Archive",
                cancelLabel: "Keep Active");
            if (!ok) return;
        }
        var res = await _suppliers.SetActiveAsync(s.Id, !s.IsActive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo(s.IsActive ? "Supplier archived." : "Supplier restored.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task DeleteSupplierAsync()
    {
        if (SelectedSupplier == null) return;
        var s = SelectedSupplier;
        var ok = await ConfirmAsync(
            "Delete Supplier?",
            $"Permanently delete '{s.Name}'? Past stock-in records will keep their saved supplier name and phone snapshot.",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _suppliers.DeleteAsync(s.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SelectedSupplier = null;
        SetInfo($"Deleted supplier '{s.Name}'.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task MarkTxPaidAsync(SupplierTxRow row)
    {
        if (SelectedSupplier == null) return;
        var mode = await ConfirmChoiceAsync(
            "Mark Purchase Paid?",
            $"Choose how {row.MedicineName} ({row.CostText}) to {SelectedSupplier.Name} was paid.",
            choiceLabel: "Payment Mode",
            choices: PaymentModes,
            defaultChoice: "CASH",
            confirmLabel: "Mark Paid",
            cancelLabel: "Cancel",
            isDanger: false);
        if (string.IsNullOrWhiteSpace(mode)) return;

        var res = await _inventory.MarkRestockPaidAsync(row.Id, mode);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Marked purchase paid via {mode}.");
        await LoadAsync();
        await LoadTransactionsAsync(SelectedSupplier.Id);
    }

    [RelayCommand]
    public async Task ExportSuppliersCsvAsync()
    {
        var suggested = $"MedLedger_Suppliers_{DateTime.Now:yyyyMMdd}.xlsx";
        var dest = await _dialogs.PickSaveFileAsync("Export Suppliers to Excel", suggested, "xlsx", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _suppliers.ExportSuppliersCsvAsync(dest, includeInactive: IncludeInactive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported {res.Value} supplier(s) to {Path.GetFileName(dest)}.");
        DesktopShell.OpenUrlOrFile(dest);
    }

    [RelayCommand]
    public async Task ImportSuppliersCsvAsync()
    {
        var src = await _dialogs.PickOpenFileAsync("Import Suppliers from Excel", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(src)) return;

        var res = await _suppliers.ImportSuppliersCsvAsync(src);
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
        => SampleCsvPreviewHandler?.Invoke(SampleCsvHelper.SuppliersPreview);
}
