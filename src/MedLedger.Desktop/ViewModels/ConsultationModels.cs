using CommunityToolkit.Mvvm.ComponentModel;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ChoiceOption(string Value, string Label)
{
    public override string ToString() => Label;
}

public partial class PrescriptionLineVm : ObservableObject
{
    private static readonly HashSet<string> PerDoseCountableUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "TABLET", "CAPSULE", "SACHET", "AMPOULE", "VIAL", "UNIT"
    };

    private static readonly HashSet<string> DoseMultipliedUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "ML", "DROP", "MG"
    };

    public bool SuppressAutoQty { get; set; }

    public Guid? Id { get; set; }
    public Guid? MedicineId { get; set; }
    [ObservableProperty] private string _medicineName = "";
    [ObservableProperty] private string _unit = "TABLET";
    [ObservableProperty] private string _dispensingSource = "IN_CLINIC";
    [ObservableProperty] private ChoiceOption? _selectedSource;
    [ObservableProperty] private string _dosage = "";
    [ObservableProperty] private string _frequency = "Morning & Night (1-0-1)";
    [ObservableProperty] private string _route = "Oral (by mouth)";
    [ObservableProperty] private string _duration = "5 days";
    [ObservableProperty] private string _instructions = "After meal";
    [ObservableProperty] private decimal _quantityPrescribed = 1;
    [ObservableProperty] private decimal _quantityDispensed = 1;
    [ObservableProperty] private bool _stockDeducted;
    [ObservableProperty] private bool _stockReturned;
    [ObservableProperty] private bool _hasReturnReversal;
    [ObservableProperty] private string _stockBadge = "";

    public bool CanReturnStock => StockDeducted && !HasReturnReversal;
    public bool IsInClinic => DispensingSource == "IN_CLINIC";
    public bool IsExternal => !IsInClinic;

    partial void OnStockDeductedChanged(bool value) => OnPropertyChanged(nameof(CanReturnStock));
    partial void OnHasReturnReversalChanged(bool value) => OnPropertyChanged(nameof(CanReturnStock));
    partial void OnDosageChanged(string value) => RecalculateEstimatedQuantity();
    partial void OnFrequencyChanged(string value) => RecalculateEstimatedQuantity();
    partial void OnDurationChanged(string value) => RecalculateEstimatedQuantity();
    partial void OnUnitChanged(string value)
    {
        OnPropertyChanged(nameof(DoseWatermark));
        RecalculateEstimatedQuantity();
    }

    public string DoseWatermark => Unit.ToUpperInvariant() switch
    {
        "ML" or "BOTTLE" => "e.g., 5 ml",
        "DROP" => "e.g., 2 drops",
        "AMPOULE" or "VIAL" => "e.g., 1 ml IM",
        "TUBE" => "Thin layer",
        "MG" => "e.g., 500 mg",
        _ => "e.g., 1 tab"
    };

    public void RecalculateEstimatedQuantity()
    {
        if (SuppressAutoQty)
            return;

        decimal? estimated = null;
        if (Frequency == "Once only (STAT)" || Duration == "Once only")
        {
            if (PerDoseCountableUnits.Contains(Unit))
                estimated = 1m;
            else if (DoseMultipliedUnits.Contains(Unit))
                estimated = ParseDoseNumber(Dosage);
        }
        else if (DoseMultipliedUnits.Contains(Unit))
        {
            var perDose = ParseDoseNumber(Dosage);
            var perDay = ParseDosesPerDay(Frequency);
            var days = ParseDurationDays(Duration);
            if (perDose is > 0 && perDay is not null && days is not null)
                estimated = perDose.Value * perDay.Value * days.Value;
        }
        else if (PerDoseCountableUnits.Contains(Unit))
        {
            var perDay = ParseDosesPerDay(Frequency);
            var days = ParseDurationDays(Duration);
            if (perDay is not null && days is not null)
                estimated = perDay.Value * days.Value;
        }

        if (estimated is null or <= 0)
            return;

        var wasMatched = IsInClinic && QuantityDispensed == QuantityPrescribed;
        QuantityPrescribed = estimated.Value;
        if (wasMatched)
            QuantityDispensed = estimated.Value;
    }

    private static decimal? ParseDoseNumber(string? dosage)
    {
        if (string.IsNullOrWhiteSpace(dosage)) return null;
        var span = dosage.Trim().AsSpan();
        var i = 0;
        while (i < span.Length && (char.IsDigit(span[i]) || span[i] == '.')) i++;
        if (i == 0) return null;
        return decimal.TryParse(span[..i], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var val) && val > 0
            ? val
            : null;
    }

    private static int? ParseDosesPerDay(string? frequency) => (frequency?.Trim() ?? "") switch
    {
        "Once only (STAT)" or "Once a day (1-0-0)" or "Afternoon only (0-1-0)" or "Night only (0-0-1)" => 1,
        "Morning & Night (1-0-1)" => 2,
        "3 times a day (1-1-1)" => 3,
        _ => null
    };

    private static int? ParseDurationDays(string? duration) => (duration?.Trim() ?? "") switch
    {
        "Once only" or "1 day" => 1,
        "3 days" => 3,
        "5 days" => 5,
        "7 days" => 7,
        "10 days" => 10,
        "14 days" => 14,
        "1 month" => 30,
        _ => null
    };

    public static readonly ChoiceOption[] SourceChoices =
    [
        new("IN_CLINIC", "From Clinic Stock"),
        new("EXTERNAL_PHARMACY", "Buy at Pharmacy")
    ];

    public ChoiceOption[] AvailableSources => SourceChoices;
    public string[] FrequencyOptions { get; } =
    [
        "Once only (STAT)",
        "Once a day (1-0-0)",
        "Morning & Night (1-0-1)",
        "3 times a day (1-1-1)",
        "Afternoon only (0-1-0)",
        "Night only (0-0-1)",
        "As needed (SOS)"
    ];
    public string[] RouteOptions { get; } =
    [
        "Oral (by mouth)",
        "Apply on skin",
        "Drops",
        "Inhaler",
        "Injection (IM/IV)"
    ];
    public string[] DurationOptions { get; } =
    [
        "Once only", "1 day", "3 days", "5 days", "7 days", "10 days", "14 days", "1 month", "Ongoing"
    ];

    public PrescriptionLineVm()
    {
        _selectedSource = SourceChoices[0];
    }

    partial void OnSelectedSourceChanged(ChoiceOption? value)
    {
        if (value == null) return;
        DispensingSource = value.Value;
        if (value.Value == "EXTERNAL_PHARMACY")
            QuantityDispensed = 0;
        else if (QuantityDispensed == 0)
            QuantityDispensed = QuantityPrescribed;
        OnPropertyChanged(nameof(IsInClinic));
        OnPropertyChanged(nameof(IsExternal));
    }

    partial void OnDispensingSourceChanged(string value)
    {
        var match = SourceChoices.FirstOrDefault(x => x.Value == value) ?? SourceChoices[0];
        if (_selectedSource?.Value != match.Value)
            SelectedSource = match;
        OnPropertyChanged(nameof(IsInClinic));
        OnPropertyChanged(nameof(IsExternal));
    }
}

public sealed record MedicinePickerOption(Guid Id, string Display, string GenericName, string BaseUnit, decimal CurrentQty, decimal UnitPrice, string StockStatus)
{
    public override string ToString() => Display;
}
