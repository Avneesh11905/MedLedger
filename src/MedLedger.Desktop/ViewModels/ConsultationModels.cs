using MedLedger.Desktop.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ChoiceOption(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record EpisodeRootOption(Guid ConsultationId, string Display)
{
    public override string ToString() => Display;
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
    [ObservableProperty] private decimal _unitPrice;
    [ObservableProperty] private string _currencySymbol = "₹";
    [ObservableProperty] private bool _stockDeducted;
    [ObservableProperty] private bool _stockReturned;
    [ObservableProperty] private bool _hasReturnReversal;
    [ObservableProperty] private string _stockBadge = "";

    public bool CanReturnStock => StockDeducted && !HasReturnReversal;
    public bool IsInClinic => DispensingSource == "IN_CLINIC";
    public string SourceShortLabel => IsInClinic ? "In Clinic" : "Pharmacy";
    public string SourceBadgeKey => IsInClinic ? "IN_CLINIC" : "EXTERNAL";
    public string SourceBadgeBg => IsInClinic ? ThemeManager.Pick("#F0FDFA", "#0A2929") : ThemeManager.Pick("#EFF6FF", "#0F2540");
    public string SourceBadgeFg => IsInClinic ? ThemeManager.Pick("#0F766E", "#5EEAD4") : ThemeManager.Pick("#1D4ED8", "#93C5FD");
    public string DoseRouteSummary => string.Join(" • ", new[]
    {
        string.IsNullOrWhiteSpace(Dosage) ? null : Dosage.Trim(),
        string.IsNullOrWhiteSpace(Route) ? null : Route.Replace(" (by mouth)", "").Trim()
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string RxSummaryLine => string.Join(" • ", new[]
    {
        string.IsNullOrWhiteSpace(DoseRouteSummary) ? null : DoseRouteSummary,
        string.IsNullOrWhiteSpace(Frequency) ? null : Frequency.Trim(),
        string.IsNullOrWhiteSpace(Duration) ? null : Duration.Trim(),
        string.IsNullOrWhiteSpace(Instructions) ? null : Instructions.Trim()
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public bool HasRxSummaryLine => !string.IsNullOrWhiteSpace(RxSummaryLine);
    public string TotalQtyText => $"{QuantityPrescribed:0.##}";
    public string GivenNowText => IsInClinic ? $"{QuantityDispensed:0.##}" : "—";
    public bool HasUnitPrice => IsInClinic && UnitPrice > 0m;
    public long LineTotalMinor => IsInClinic && QuantityDispensed > 0m && UnitPrice > 0m
        ? ScaledMath.ComputeLineChargeMinor(ScaledMath.ToMilliUnits(QuantityDispensed), ScaledMath.ToMinorUnits(UnitPrice))
        : 0L;
    public decimal LineTotal => ScaledMath.FromMinorUnits(LineTotalMinor);
    public string LineTotalText => LineTotalMinor > 0L ? $"{CurrencySymbol}{LineTotal:N2}" : "—";
    public string UnitPriceText => HasUnitPrice ? $"{CurrencySymbol}{UnitPrice:N2} / {Unit.ToLowerInvariant()}" : "";

    partial void OnStockDeductedChanged(bool value) => OnPropertyChanged(nameof(CanReturnStock));
    partial void OnHasReturnReversalChanged(bool value) => OnPropertyChanged(nameof(CanReturnStock));
    partial void OnDosageChanged(string value)
    {
        OnPropertyChanged(nameof(DoseRouteSummary));
        OnPropertyChanged(nameof(RxSummaryLine));
        OnPropertyChanged(nameof(HasRxSummaryLine));
        RecalculateEstimatedQuantity();
    }
    partial void OnRouteChanged(string value)
    {
        OnPropertyChanged(nameof(DoseRouteSummary));
        OnPropertyChanged(nameof(RxSummaryLine));
        OnPropertyChanged(nameof(HasRxSummaryLine));
    }
    partial void OnFrequencyChanged(string value)
    {
        OnPropertyChanged(nameof(RxSummaryLine));
        OnPropertyChanged(nameof(HasRxSummaryLine));
        RecalculateEstimatedQuantity();
    }
    partial void OnDurationChanged(string value)
    {
        OnPropertyChanged(nameof(RxSummaryLine));
        OnPropertyChanged(nameof(HasRxSummaryLine));
        RecalculateEstimatedQuantity();
    }
    partial void OnInstructionsChanged(string value)
    {
        OnPropertyChanged(nameof(RxSummaryLine));
        OnPropertyChanged(nameof(HasRxSummaryLine));
    }
    partial void OnQuantityPrescribedChanged(decimal value) => OnPropertyChanged(nameof(TotalQtyText));
    partial void OnQuantityDispensedChanged(decimal value)
    {
        OnPropertyChanged(nameof(GivenNowText));
        NotifyPricingChanged();
    }
    partial void OnUnitPriceChanged(decimal value) => NotifyPricingChanged();
    partial void OnCurrencySymbolChanged(string value) => NotifyPricingChanged();
    partial void OnUnitChanged(string value)
    {
        OnPropertyChanged(nameof(DoseWatermark));
        NotifyPricingChanged();
        RecalculateEstimatedQuantity();
    }

    public PrescriptionLineVm Clone()
    {
        var copy = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Id = Id,
            MedicineId = MedicineId,
            MedicineName = MedicineName,
            Unit = Unit,
            DispensingSource = DispensingSource,
            Dosage = Dosage,
            Frequency = Frequency,
            Route = Route,
            Duration = Duration,
            Instructions = Instructions,
            QuantityPrescribed = QuantityPrescribed,
            QuantityDispensed = QuantityDispensed,
            UnitPrice = UnitPrice,
            CurrencySymbol = CurrencySymbol,
            StockDeducted = StockDeducted,
            StockReturned = StockReturned,
            HasReturnReversal = HasReturnReversal,
            StockBadge = StockBadge
        };
        copy.SuppressAutoQty = false;
        return copy;
    }

    public void CopyFrom(PrescriptionLineVm src)
    {
        SuppressAutoQty = true;
        MedicineId = src.MedicineId;
        MedicineName = src.MedicineName;
        Unit = src.Unit;
        StockBadge = src.StockBadge;
        DispensingSource = src.DispensingSource;
        Dosage = src.Dosage;
        Frequency = src.Frequency;
        Route = src.Route;
        Duration = src.Duration;
        Instructions = src.Instructions;
        QuantityPrescribed = src.QuantityPrescribed;
        QuantityDispensed = src.IsInClinic ? src.QuantityDispensed : 0m;
        UnitPrice = src.UnitPrice;
        CurrencySymbol = src.CurrencySymbol;
        SuppressAutoQty = false;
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
        if (wasMatched || (IsInClinic && QuantityDispensed > estimated.Value))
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

    private static readonly string[] SharedFrequencyOptions =
    [
        "Once only (STAT)",
        "Once a day (1-0-0)",
        "Morning & Night (1-0-1)",
        "3 times a day (1-1-1)",
        "Afternoon only (0-1-0)",
        "Night only (0-0-1)",
        "As needed (SOS)"
    ];
    private static readonly string[] SharedRouteOptions =
    [
        "Oral (by mouth)",
        "Apply on skin",
        "Drops",
        "Inhaler",
        "Injection (IM/IV)"
    ];
    private static readonly string[] SharedDurationOptions =
    [
        "Once only", "1 day", "3 days", "5 days", "7 days", "10 days", "14 days", "1 month", "Ongoing"
    ];

    public ChoiceOption[] AvailableSources => SourceChoices;
    public string[] FrequencyOptions => SharedFrequencyOptions;
    public string[] RouteOptions => SharedRouteOptions;
    public string[] DurationOptions => SharedDurationOptions;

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
        NotifySourceChanged();
    }

    partial void OnDispensingSourceChanged(string value)
    {
        var match = SourceChoices.FirstOrDefault(x => x.Value == value) ?? SourceChoices[0];
        if (_selectedSource?.Value != match.Value)
            SelectedSource = match;
        NotifySourceChanged();
    }

    private void NotifySourceChanged()
    {
        OnPropertyChanged(nameof(IsInClinic));
        OnPropertyChanged(nameof(SourceShortLabel));
        OnPropertyChanged(nameof(SourceBadgeBg));
        OnPropertyChanged(nameof(SourceBadgeFg));
        OnPropertyChanged(nameof(GivenNowText));
        NotifyPricingChanged();
    }

    private void NotifyPricingChanged()
    {
        OnPropertyChanged(nameof(HasUnitPrice));
        OnPropertyChanged(nameof(LineTotalMinor));
        OnPropertyChanged(nameof(LineTotal));
        OnPropertyChanged(nameof(LineTotalText));
        OnPropertyChanged(nameof(UnitPriceText));
    }
}

public sealed record BillLineVm(string Label, string AmountText, bool IsMuted = false)
{
    public string LabelColor => IsMuted ? ThemeManager.Pick("#94A3B8", "#64748B") : ThemeManager.Pick("#475569", "#94A3B8");
    public string AmountColor => IsMuted ? ThemeManager.Pick("#94A3B8", "#64748B") : ThemeManager.Pick("#0F172A", "#E2E8F0");
}

public sealed record MedicinePickerOption(
    Guid Id,
    string Display,
    string GenericName,
    string BaseUnit,
    decimal UnitPrice,
    string StockStatus,
    decimal AvailableQuantity = 0m)
{
    public override string ToString() => Display;
}

public sealed record PrescriptionTemplateMedicine(
    string MedicineName,
    string Unit,
    string DispensingSource,
    string? Dosage,
    string? Frequency,
    string? Route,
    string? Duration,
    string? Instructions,
    decimal QuantityPrescribed);

public sealed record PrescriptionTemplate(
    string Name,
    string? Diagnosis,
    IReadOnlyList<PrescriptionTemplateMedicine> Medicines);
