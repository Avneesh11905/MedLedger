using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ClinicTreatmentItem(string Name, decimal Fee, Guid? Id = null)
{
    public override string ToString() => Name == "None" ? "None" : $"{Name} ({Fee:N2})";
}

public sealed record TreatmentRowVm(Guid Id, string Name, decimal Fee, string CurrencySymbol)
{
    public string FeeText => $"{CurrencySymbol}{Fee:N2}";
}

public partial class TreatmentsViewModel : ViewModelBase
{
    private readonly ITreatmentService _treatments;
    private readonly ISettingsService _settings;
    private readonly List<TreatmentRowVm> _allItems = [];
    private string _currencySymbol = "₹";

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _newTreatmentName = "";
    [ObservableProperty] private decimal _newTreatmentFee;

    [ObservableProperty] private bool _isEditing;
    private Guid? _editingId;
    [ObservableProperty] private string _editName = "";
    [ObservableProperty] private decimal _editFee;

    [ObservableProperty] private string _currencySymbolDisplay = "₹";
    [ObservableProperty] private string _countSummary = "0 treatments";
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _hasFilteredItems;

    public ObservableCollection<TreatmentRowVm> FilteredTreatments { get; } = [];

    public TreatmentsViewModel(ITreatmentService treatments, ISettingsService settings)
    {
        _treatments = treatments;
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
            var rows = await _treatments.SearchAsync(null);
            foreach (var t in rows)
                _allItems.Add(new TreatmentRowVm(t.Id, t.Name, ScaledMath.FromMinorUnits(t.FeeMinor), _currencySymbol));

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
        FilteredTreatments.Clear();
        foreach (var row in _allItems)
        {
            if (!string.IsNullOrEmpty(q) && !row.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredTreatments.Add(row);
        }

        HasItems = _allItems.Count > 0;
        HasFilteredItems = FilteredTreatments.Count > 0;
        CountSummary = _allItems.Count == 1 ? "1 treatment" : $"{_allItems.Count} treatments";
    }
}
