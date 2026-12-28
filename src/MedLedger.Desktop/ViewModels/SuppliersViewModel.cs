using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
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
    bool IsActive);

public sealed record SupplierTxRow(
    Guid Id,
    string DateLocal,
    string MedicineName,
    string QtyText,
    string CostText,
    string? PaymentStatus,
    string? PaymentMode)
{
    public bool HasPaymentStatus => !string.IsNullOrWhiteSpace(PaymentStatus);
    public bool CanMarkPaid => PaymentStatus == "UNPAID";
}

public partial class SuppliersViewModel : ViewModelBase
{
    private readonly ISupplierService _suppliers;
    private readonly IInventoryService _inventory;

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private bool _includeInactive;
    [ObservableProperty] private bool _onlyUnpaidTxs;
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

    public bool HasSelectedSupplier => SelectedSupplier != null;
    public bool IsDetailVisible => !IsEditorOpen && SelectedSupplier != null;
    public string EditorTitle => IsEditing ? "Edit Supplier" : "New Supplier";
    public string[] PaymentModes { get; } = DomainConstants.ValidPaymentModes;

    public ObservableCollection<SupplierRow> Suppliers { get; } = [];
    public ObservableCollection<SupplierTxRow> Transactions { get; } = [];

    public SuppliersViewModel(ISupplierService suppliers, IInventoryService inventory)
    {
        _suppliers = suppliers;
        _inventory = inventory;
    }

    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();
    partial void OnOnlyUnpaidTxsChanged(bool value)
    {
        if (SelectedSupplier != null) _ = LoadTransactionsAsync(SelectedSupplier.Id);
    }
    partial void OnIsEditorOpenChanged(bool value) => OnPropertyChanged(nameof(IsDetailVisible));
    partial void OnIsEditingChanged(bool value) => OnPropertyChanged(nameof(EditorTitle));
    partial void OnSelectedSupplierChanged(SupplierRow? value)
    {
        IsEditorOpen = false;
        OnPropertyChanged(nameof(HasSelectedSupplier));
        OnPropertyChanged(nameof(IsDetailVisible));
        if (value != null) _ = LoadTransactionsAsync(value.Id);
        else Transactions.Clear();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var prevId = SelectedSupplier?.Id;
            var list = await _suppliers.SearchAsync(SearchQuery, IncludeInactive);
            Suppliers.Clear();
            foreach (var s in list)
            {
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

            if (prevId.HasValue)
                SelectedSupplier = Suppliers.FirstOrDefault(x => x.Id == prevId.Value);
        }
        catch (Exception ex)
        {
            SetError($"Failed to load suppliers: {ex.Message}");
        }
    }

    private async Task LoadTransactionsAsync(Guid supplierId)
    {
        Transactions.Clear();
        var items = await _suppliers.GetTransactionsAsync(supplierId, OnlyUnpaidTxs);
        foreach (var tx in items)
        {
            var local = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(tx.CreatedAt), TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm");
            var unit = tx.Medicine?.BaseUnit ?? "UNIT";
            var medName = tx.Medicine is null ? "Medicine" : (string.IsNullOrWhiteSpace(tx.Medicine.BrandName) ? tx.Medicine.GenericName : $"{tx.Medicine.GenericName} ({tx.Medicine.BrandName})");
            var cost = tx.TotalCostMinor.HasValue ? ScaledMath.FormatMoney(tx.TotalCostMinor.Value, "INR") : "—";
            Transactions.Add(new SupplierTxRow(
                tx.Id,
                local,
                medName,
                ScaledMath.FormatQuantity(tx.QuantityDeltaMilli, unit),
                cost,
                tx.PaymentStatus,
                tx.PaymentMode));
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
}
