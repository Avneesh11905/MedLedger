using MedLedger.Desktop.Helpers;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed class MedicineChoiceItem
{
    public string Name { get; }
    public string Display { get; }
    public bool IsCatalog { get; }
    public MedicinePickerOption? CatalogOption { get; }
    public string BadgeText { get; }
    public string BadgeKey { get; }
    public string BadgeBg { get; }
    public string BadgeFg { get; }
    public bool CanRemove { get; }
    public IRelayCommand RemoveCommand { get; }

    public MedicineChoiceItem(
        string name,
        string display,
        MedicinePickerOption? catalogOption,
        string badgeText,
        string badgeBg,
        string badgeFg,
        bool canRemove,
        Action<MedicineChoiceItem> onRemove,
        string badgeKey = "UNKNOWN")
    {
        Name = name;
        Display = display;
        IsCatalog = catalogOption is not null;
        CatalogOption = catalogOption;
        BadgeText = badgeText;
        BadgeKey = badgeKey;
        BadgeBg = badgeBg;
        BadgeFg = badgeFg;
        CanRemove = canRemove;
        RemoveCommand = new RelayCommand(() => onRemove(this));
    }

    public override string ToString() => Display;
}

public sealed partial class MedicineEntryDialogViewModel : ObservableObject
{
    private TaskCompletionSource<PrescriptionLineVm?>? _pending;
    private string _currencySymbol = "₹";
    private bool _syncingPicker;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _dialogTitle = "Add Medicine";
    [ObservableProperty] private string _saveButtonLabel = "Add Medicine";
    [ObservableProperty] private PrescriptionLineVm? _draft;
    [ObservableProperty] private string? _inlineError;
    [ObservableProperty] private MedicineChoiceItem? _selectedMedicineChoice;
    [ObservableProperty] private string _medicineSearchText = "";

    public ObservableCollection<MedicineChoiceItem> AllMedicineChoices { get; } = [];
    public Action<string>? ExternalMedicineAdded { get; set; }
    public Action<string>? ExternalMedicineRemoved { get; set; }

    public bool HasDraft => Draft != null;
    public bool IsGivenNowEditable => Draft?.IsInClinic == true;
    public bool CanChangeSource => SelectedMedicineChoice?.IsCatalog == true && SelectedMedicineChoice.CatalogOption?.StockStatus != StockStatus.OutOfStock;
    public string MedicineSubtitle => string.IsNullOrWhiteSpace(Draft?.MedicineName) ? "Choose or add a medicine below" : Draft.MedicineName;

    public string? StockWarningText
    {
        get
        {
            if (Draft is null || !Draft.IsInClinic || SelectedMedicineChoice?.CatalogOption is not { } m)
                return null;
            var unit = m.BaseUnit.ToLowerInvariant();
            if (m.StockStatus == StockStatus.OutOfStock || m.AvailableQuantity <= 0m)
                return "Out of stock in clinic — switch to Outside Pharmacy or pick another medicine.";
            if (Draft.QuantityDispensed > m.AvailableQuantity)
                return $"Only {m.AvailableQuantity:0.##} {unit} left in clinic — {Draft.QuantityDispensed:0.##} requested.";
            if (m.StockStatus is StockStatus.LowStock or StockStatus.Critical)
                return $"Low clinic stock: {m.AvailableQuantity:0.##} {unit} left.";
            return null;
        }
    }
    public bool ShowStockWarning => !string.IsNullOrWhiteSpace(StockWarningText);
    public bool CanSwitchToOutsidePharmacy => ShowStockWarning && Draft?.IsInClinic == true;

    private void NotifyStockWarning()
    {
        OnPropertyChanged(nameof(StockWarningText));
        OnPropertyChanged(nameof(ShowStockWarning));
        OnPropertyChanged(nameof(CanSwitchToOutsidePharmacy));
    }

    [RelayCommand]
    public void SwitchToOutsidePharmacy()
    {
        if (Draft is null) return;
        Draft.DispensingSource = "EXTERNAL_PHARMACY";
        Draft.QuantityDispensed = 0;
        InlineError = null;
        OnPropertyChanged(nameof(IsGivenNowEditable));
        NotifyStockWarning();
    }

    partial void OnDraftChanged(PrescriptionLineVm? value)
    {
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(IsGivenNowEditable));
        OnPropertyChanged(nameof(CanChangeSource));
        OnPropertyChanged(nameof(MedicineSubtitle));
    }

    partial void OnSelectedMedicineChoiceChanged(MedicineChoiceItem? value)
    {
        OnPropertyChanged(nameof(CanChangeSource));
        if (_syncingPicker || Draft == null || value == null)
            return;

        ApplyChoice(value);
    }

    public Task<PrescriptionLineVm?> ShowAsync(
        string title,
        PrescriptionLineVm draft,
        bool isEditing,
        IReadOnlyList<MedicinePickerOption>? catalog = null,
        IReadOnlyList<string>? externalNames = null,
        string currencySymbol = "₹")
    {
        _pending?.TrySetResult(null);
        if (Draft != null)
            Draft.PropertyChanged -= OnDraftPropertyChanged;

        _currencySymbol = currencySymbol;
        DialogTitle = title;
        SaveButtonLabel = isEditing ? "Save Changes" : "Add Medicine";
        InlineError = null;

        AllMedicineChoices.Clear();
        if (catalog != null)
        {
            foreach (var m in catalog)
            {
                var (bg, fg) = m.StockStatus switch
                {
                    StockStatus.InStock => ThemeManager.ResolveStatusColors("IN_STOCK"),
                    StockStatus.LowStock => ThemeManager.ResolveStatusColors("LOW_STOCK"),
                    StockStatus.Critical => ThemeManager.ResolveStatusColors("CRITICAL"),
                    _ => ThemeManager.ResolveStatusColors("OUT_OF_STOCK")
                };
                // Extract the stock label from Display (e.g., "IN STOCK: 200 tabs").
                var bracketIdx = m.Display.IndexOf('[');
                var badge = bracketIdx >= 0 ? m.Display[bracketIdx..].Trim().Trim('[', ']') : StockStatus.ToDisplayLabel(m.StockStatus);
                AllMedicineChoices.Add(new MedicineChoiceItem(
                    m.GenericName,
                    m.Display,
                    m,
                    badge,
                    bg,
                    fg,
                    canRemove: false,
                    RemoveExternalChoice,
                    badgeKey: m.StockStatus));
            }
        }

        if (externalNames != null)
        {
            foreach (var ext in externalNames)
            {
                var trimmed = ext.Trim();
                if (trimmed.Length == 0) continue;
                if (AllMedicineChoices.Any(x => string.Equals(x.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
                    continue;
                AllMedicineChoices.Add(CreateExternalChoice(trimmed));
            }
        }

        _syncingPicker = true;
        try
        {
            Draft = draft;
            MedicineChoiceItem? match = null;
            if (draft.MedicineId.HasValue)
                match = AllMedicineChoices.FirstOrDefault(x => x.CatalogOption?.Id == draft.MedicineId.Value);
            else if (!string.IsNullOrWhiteSpace(draft.MedicineName))
                match = AllMedicineChoices.FirstOrDefault(x => !x.IsCatalog && string.Equals(x.Name, draft.MedicineName, StringComparison.OrdinalIgnoreCase));

            SelectedMedicineChoice = match;
            MedicineSearchText = match?.Display ?? draft.MedicineName;
        }
        finally
        {
            _syncingPicker = false;
        }

        OnPropertyChanged(nameof(CanChangeSource));
        NotifyStockWarning();
        Draft.PropertyChanged += OnDraftPropertyChanged;
        IsOpen = true;

        _pending = new TaskCompletionSource<PrescriptionLineVm?>();
        return _pending.Task;
    }

    public void AddOrSelectCustomMedicine(string rawName)
    {
        var name = rawName.Trim();
        if (name.Length == 0 || Draft == null)
            return;

        var existing = AllMedicineChoices.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = CreateExternalChoice(name);
            AllMedicineChoices.Add(existing);
            ExternalMedicineAdded?.Invoke(name);
        }

        _syncingPicker = true;
        try
        {
            SelectedMedicineChoice = existing;
            MedicineSearchText = existing.Display;
        }
        finally
        {
            _syncingPicker = false;
        }

        OnPropertyChanged(nameof(CanChangeSource));
        ApplyChoice(existing);
    }

    private MedicineChoiceItem CreateExternalChoice(string name)
        => new(name, name, catalogOption: null, "Outside", ThemeManager.Pick("#EFF6FF", "#0F2540"), ThemeManager.Pick("#1D4ED8", "#93C5FD"), canRemove: true, RemoveExternalChoice, badgeKey: "EXTERNAL");

    private void RemoveExternalChoice(MedicineChoiceItem item)
    {
        if (item.IsCatalog) return;

        AllMedicineChoices.Remove(item);
        if (ReferenceEquals(SelectedMedicineChoice, item))
        {
            _syncingPicker = true;
            try
            {
                SelectedMedicineChoice = null;
                MedicineSearchText = "";
                if (Draft != null)
                {
                    Draft.MedicineId = null;
                    Draft.MedicineName = "";
                    Draft.UnitPrice = 0m;
                    Draft.StockBadge = "Choose medicine";
                }
            }
            finally
            {
                _syncingPicker = false;
            }
            OnPropertyChanged(nameof(CanChangeSource));
            OnPropertyChanged(nameof(MedicineSubtitle));
        }

        ExternalMedicineRemoved?.Invoke(item.Name);
    }

    private void ApplyChoice(MedicineChoiceItem choice)
    {
        if (Draft == null) return;

        Draft.SuppressAutoQty = true;
        if (choice.CatalogOption is { } m)
        {
            var outOfStock = m.StockStatus == StockStatus.OutOfStock;
            Draft.MedicineId = m.Id;
            Draft.MedicineName = m.GenericName;
            Draft.Unit = m.BaseUnit;
            Draft.UnitPrice = m.UnitPrice;
            Draft.CurrencySymbol = _currencySymbol;
            Draft.DispensingSource = outOfStock ? "EXTERNAL_PHARMACY" : "IN_CLINIC";
            Draft.StockBadge = $"{StockStatus.ToDisplayLabel(m.StockStatus)} • {m.BaseUnit}";
            Draft.QuantityPrescribed = 1m;
            Draft.QuantityDispensed = outOfStock ? 0m : 1m;
            ConsultationViewModel.ApplyUnitDefaults(Draft);
            Draft.SuppressAutoQty = false;
            Draft.RecalculateEstimatedQuantity();
            Draft.QuantityDispensed = outOfStock ? 0 : Draft.QuantityPrescribed;
        }
        else
        {
            Draft.MedicineId = null;
            Draft.MedicineName = choice.Name;
            Draft.Unit = "TABLET";
            Draft.UnitPrice = 0m;
            Draft.CurrencySymbol = _currencySymbol;
            Draft.DispensingSource = "EXTERNAL_PHARMACY";
            Draft.StockBadge = "Pharmacy";
            Draft.SuppressAutoQty = false;
            Draft.RecalculateEstimatedQuantity();
            Draft.QuantityDispensed = 0;
        }

        InlineError = null;
        OnPropertyChanged(nameof(IsGivenNowEditable));
        OnPropertyChanged(nameof(CanChangeSource));
        OnPropertyChanged(nameof(MedicineSubtitle));
        NotifyStockWarning();
    }

    private void OnDraftPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (Draft == null) return;

        if (e.PropertyName is nameof(PrescriptionLineVm.IsInClinic) or nameof(PrescriptionLineVm.DispensingSource))
        {
            if (Draft.IsInClinic && !Draft.MedicineId.HasValue && SelectedMedicineChoice?.CatalogOption is { } m)
            {
                Draft.MedicineId = m.Id;
                Draft.Unit = m.BaseUnit;
                Draft.UnitPrice = m.UnitPrice;
                Draft.StockBadge = $"{StockStatus.ToDisplayLabel(m.StockStatus)} • {m.BaseUnit}";
            }
            OnPropertyChanged(nameof(IsGivenNowEditable));
        }
        else if (e.PropertyName == nameof(PrescriptionLineVm.MedicineName))
            OnPropertyChanged(nameof(MedicineSubtitle));

        if (e.PropertyName is nameof(PrescriptionLineVm.QuantityDispensed) or nameof(PrescriptionLineVm.QuantityPrescribed))
            InlineError = null;

        if (e.PropertyName is nameof(PrescriptionLineVm.QuantityDispensed) or nameof(PrescriptionLineVm.QuantityPrescribed)
            or nameof(PrescriptionLineVm.IsInClinic) or nameof(PrescriptionLineVm.DispensingSource))
            NotifyStockWarning();
    }

    [RelayCommand]
    public void Save()
    {
        if (Draft == null)
        {
            Cancel();
            return;
        }

        // If user typed a brand-new medicine name without explicitly clicking Use "...", accept and remember it.
        if (string.IsNullOrWhiteSpace(Draft.MedicineName) && !string.IsNullOrWhiteSpace(MedicineSearchText))
            AddOrSelectCustomMedicine(MedicineSearchText);

        if (string.IsNullOrWhiteSpace(Draft.MedicineName))
        {
            InlineError = "Select or type a medicine name.";
            return;
        }

        if (Draft.QuantityPrescribed <= 0)
        {
            InlineError = "Total Qty must be greater than 0. Check Dose, How often, and For how long.";
            return;
        }

        if (Draft.IsInClinic)
        {
            if (!Draft.MedicineId.HasValue)
            {
                InlineError = $"'{Draft.MedicineName}' is not in clinic stock. Select a clinic medicine or set 'Where to get' to Buy at Pharmacy.";
                return;
            }
            if (Draft.QuantityDispensed < 0)
            {
                InlineError = "Given Now cannot be negative.";
                return;
            }
            if (Draft.QuantityDispensed > Draft.QuantityPrescribed)
            {
                InlineError = $"Given Now ({Draft.QuantityDispensed:0.##}) cannot be more than Total Qty ({Draft.QuantityPrescribed:0.##}).";
                return;
            }
        }
        else
        {
            Draft.QuantityDispensed = 0;
        }

        Resolve(Draft);
    }

    [RelayCommand]
    public void Cancel() => Resolve(null);

    private void Resolve(PrescriptionLineVm? result)
    {
        if (Draft != null)
            Draft.PropertyChanged -= OnDraftPropertyChanged;

        IsOpen = false;
        var tcs = _pending;
        _pending = null;
        Draft = null;
        SelectedMedicineChoice = null;
        MedicineSearchText = "";
        InlineError = null;
        tcs?.TrySetResult(result);
    }
}
