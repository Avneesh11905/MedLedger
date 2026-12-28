using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ClinicTreatmentItem(string Name, decimal Fee)
{
    public override string ToString() => Name == "None" ? "None" : $"{Name} ({Fee:N2})";
}

public sealed record TreatmentRowVm(string Name, decimal Fee, string CurrencySymbol, int Index)
{
    public string FeeText => $"{CurrencySymbol}{Fee:N2}";
}

public partial class TreatmentsViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly List<ClinicTreatmentItem> _allItems = [];
    private string _currencySymbol = "₹";

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _newTreatmentName = "";
    [ObservableProperty] private decimal _newTreatmentFee;

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private int _editingIndex = -1;
    [ObservableProperty] private string _editName = "";
    [ObservableProperty] private decimal _editFee;

    [ObservableProperty] private string _currencySymbolDisplay = "₹";
    [ObservableProperty] private string _countSummary = "0 treatments";
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _hasFilteredItems;

    public ObservableCollection<TreatmentRowVm> FilteredTreatments { get; } = [];

    public TreatmentsViewModel(ISettingsService settings)
    {
        _settings = settings;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var code = await _settings.GetAsync(SettingsKeys.CurrencyCode, DomainConstants.DefaultCurrency);
            _currencySymbol = ScaledMath.CurrencySymbol(code);
            CurrencySymbolDisplay = _currencySymbol;

            _allItems.Clear();
            var raw = await _settings.GetAsync(SettingsKeys.TreatmentsCatalogJson, "");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var items = JsonSerializer.Deserialize<List<ClinicTreatmentItem>>(raw);
                if (items != null)
                    _allItems.AddRange(items.Where(t => !string.IsNullOrWhiteSpace(t.Name)));
            }

            ApplyFilter();
        }
        catch (Exception ex)
        {
            SetError($"Failed to load treatments: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task AddTreatmentAsync()
    {
        var name = NewTreatmentName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            SetError("Enter a treatment name.");
            return;
        }
        if (NewTreatmentFee < 0)
        {
            SetError("Price cannot be negative.");
            return;
        }

        _allItems.Add(new ClinicTreatmentItem(name, Math.Round(NewTreatmentFee, 2)));
        NewTreatmentName = "";
        NewTreatmentFee = 0;
        await SaveCatalogAsync($"Added treatment: {name}.");
    }

    [RelayCommand]
    public void StartEdit(TreatmentRowVm row)
    {
        if (row.Index < 0 || row.Index >= _allItems.Count) return;
        EditingIndex = row.Index;
        EditName = row.Name;
        EditFee = row.Fee;
        IsEditing = true;
    }

    [RelayCommand]
    public async Task SaveEditAsync()
    {
        if (!IsEditing || EditingIndex < 0 || EditingIndex >= _allItems.Count) return;
        var name = EditName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            SetError("Treatment name cannot be empty.");
            return;
        }
        if (EditFee < 0)
        {
            SetError("Price cannot be negative.");
            return;
        }

        _allItems[EditingIndex] = new ClinicTreatmentItem(name, Math.Round(EditFee, 2));
        CancelEdit();
        await SaveCatalogAsync($"Updated treatment: {name}.");
    }

    [RelayCommand]
    public void CancelEdit()
    {
        IsEditing = false;
        EditingIndex = -1;
        EditName = "";
        EditFee = 0;
    }

    [RelayCommand]
    public async Task RemoveTreatmentAsync(TreatmentRowVm row)
    {
        if (row.Index < 0 || row.Index >= _allItems.Count) return;
        var ok = await ConfirmAsync(
            "Remove Treatment?",
            $"Remove '{row.Name}' ({row.FeeText}) from your clinic treatments catalog? Past finalized consultations will keep their saved amounts.",
            confirmLabel: "Remove",
            cancelLabel: "Keep");
        if (!ok) return;

        _allItems.RemoveAt(row.Index);
        if (EditingIndex == row.Index) CancelEdit();
        else if (EditingIndex > row.Index) EditingIndex--;

        await SaveCatalogAsync($"Removed treatment: {row.Name}.");
    }

    private async Task SaveCatalogAsync(string statusMessage)
    {
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.TreatmentsCatalogJson] = JsonSerializer.Serialize(_allItems)
        });
        ApplyFilter();
        SetInfo(statusMessage);
    }

    private void ApplyFilter()
    {
        var q = SearchQuery.Trim();
        FilteredTreatments.Clear();
        for (var i = 0; i < _allItems.Count; i++)
        {
            var t = _allItems[i];
            if (!string.IsNullOrEmpty(q) && !t.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredTreatments.Add(new TreatmentRowVm(t.Name, t.Fee, _currencySymbol, i));
        }

        HasItems = _allItems.Count > 0;
        HasFilteredItems = FilteredTreatments.Count > 0;
        CountSummary = _allItems.Count == 1 ? "1 treatment" : $"{_allItems.Count} treatments";
    }
}
