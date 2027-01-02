using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public partial class ConsultationViewModel : ViewModelBase
{
    private readonly IConsultationService _consultations;
    private readonly IInventoryService _inventory;
    private readonly IReportPdfService _reports;
    private readonly IPatientService _patients;
    private readonly IFileDialogService _dialogs;
    private readonly ISettingsService _settings;
    private readonly ITreatmentService _treatments;

    [ObservableProperty] private Guid? _consultationId;
    [ObservableProperty] private string _patientHeader = "Select an appointment to begin consultation";
    [ObservableProperty] private string _consultationStatus = "DRAFT";
    [ObservableProperty] private bool _isFinalized;
    [ObservableProperty] private bool _isDraft = true;
    [ObservableProperty] private bool _isEmailConfigured;
    [ObservableProperty] private string _currencyCode = "INR";
    [ObservableProperty] private string _autoSaveStatus = "";
    [ObservableProperty] private string _paymentSaveStatus = "";

    private CancellationTokenSource? _autoSaveCts;
    private readonly SemaphoreSlim _autoSaveGate = new(1, 1);
    private readonly List<PrescriptionLineVm> _subscribedItems = [];
    private bool _suppressAutoSave;
    private bool _hasPendingAutoSave;
    private bool _hasPendingPaymentSave;
    private decimal _previousMedicineCharge;
    private decimal _previousTreatmentChargeOverride;
    private decimal _previousConsultationFee;

    internal TimeSpan AutoSaveDebounce { get; set; } = TimeSpan.FromMilliseconds(700);
    internal bool HasPendingAutoSave => _hasPendingAutoSave;

    private static readonly HashSet<string> AutoSaveDraftProperties = new(StringComparer.Ordinal)
    {
        nameof(VitalBp), nameof(VitalTemp), nameof(VitalTempUnit), nameof(VitalPulse), nameof(VitalSpo2), nameof(VitalWeight),
        nameof(ChiefComplaint), nameof(DiagnosisSummary), nameof(ClinicalNotes),
        nameof(FollowUpMode), nameof(FollowUpAmount), nameof(FollowUpDateValue),
        nameof(ConsultationFee), nameof(TreatmentChargeOverride), nameof(MedicineCharge), nameof(DiscountAmount), nameof(DiscountPercent),
        nameof(WaiveConsultationFee), nameof(WaiveTreatmentCharge), nameof(WaiveMedicineCharge),
        nameof(VisitType), nameof(FollowUpOfConsultationId)
    };

    private static readonly HashSet<string> AutoSavePaymentProperties = new(StringComparer.Ordinal)
    {
        nameof(ConsultationFee), nameof(TreatmentChargeOverride), nameof(MedicineCharge), nameof(DiscountAmount),
        nameof(DiscountPercent), nameof(PaymentStatus), nameof(PaymentMode),
        nameof(WaiveConsultationFee), nameof(WaiveTreatmentCharge), nameof(WaiveMedicineCharge)
    };

    private static readonly HashSet<string> AutoSaveItemProperties = new(StringComparer.Ordinal)
    {
        nameof(PrescriptionLineVm.MedicineName),
        nameof(PrescriptionLineVm.Unit),
        nameof(PrescriptionLineVm.DispensingSource),
        nameof(PrescriptionLineVm.Dosage),
        nameof(PrescriptionLineVm.Frequency),
        nameof(PrescriptionLineVm.Route),
        nameof(PrescriptionLineVm.Duration),
        nameof(PrescriptionLineVm.Instructions),
        nameof(PrescriptionLineVm.QuantityPrescribed),
        nameof(PrescriptionLineVm.QuantityDispensed)
    };

    // Clinical fields — structured vitals + flexible follow-up + quick diagnosis chips
    [ObservableProperty] private string _vitalBp = "";
    [ObservableProperty] private string _vitalTemp = "";
    [ObservableProperty] private string _vitalTempUnit = "F";
    public bool IsTempFahrenheit => !string.Equals(VitalTempUnit, "C", StringComparison.OrdinalIgnoreCase);
    public bool IsTempCelsius => string.Equals(VitalTempUnit, "C", StringComparison.OrdinalIgnoreCase);
    public string TempWatermark => IsTempCelsius ? "37.0" : "98.6";

    partial void OnVitalTempUnitChanged(string value)
    {
        OnPropertyChanged(nameof(IsTempFahrenheit));
        OnPropertyChanged(nameof(IsTempCelsius));
        OnPropertyChanged(nameof(TempWatermark));
    }
    [ObservableProperty] private string _vitalPulse = "";
    [ObservableProperty] private string _vitalSpo2 = "";
    [ObservableProperty] private string _vitalWeight = "";
    [ObservableProperty] private string _chiefComplaint = "";
    [ObservableProperty] private string _diagnosisSummary = "";
    [ObservableProperty] private string _clinicalNotes = "";

    // Flexible follow-up controls
    [ObservableProperty] private string _followUpMode = "None";
    [ObservableProperty] private int _followUpAmount = 5;
    [ObservableProperty] private DateTime? _followUpDateValue;
    [ObservableProperty] private string _followUpPreviewText = "No follow-up scheduled";

    public string[] FollowUpModes { get; } = ["None", "Days", "Weeks", "Months", "Specific Date"];
    public bool IsFollowUpRelative => FollowUpMode is "Days" or "Weeks" or "Months";
    public bool IsFollowUpSpecificDate => FollowUpMode == "Specific Date";

    public string[] CommonDiagnoses { get; } =
    [
        "Viral Fever", "Upper Respiratory Infection", "Acute Gastroenteritis",
        "Hypertension", "Type 2 Diabetes", "Allergic Rhinitis",
        "Migraine", "Gastritis / GERD", "UTI", "Routine Checkup"
    ];

    // Treatments catalog & selection
    [ObservableProperty] private decimal _defaultConsultationFee;
    [ObservableProperty] private decimal _followUpConsultationFee;
    [ObservableProperty] private string _visitType = "FIRST_VISIT";
    [ObservableProperty] private Guid? _followUpOfConsultationId;
    [ObservableProperty] private PatientConsultationDetailVm? _episodeFirstVisit;
    [ObservableProperty] private EpisodeRootOption? _selectedEpisodeRootOption;
    private readonly List<Consultation> _patientRawHistory = [];
    public ObservableCollection<PatientConsultationDetailVm> EpisodeFollowUps { get; } = [];
    public ObservableCollection<EpisodeRootOption> EpisodeRootOptions { get; } = [];
    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);
    public bool IsFirstVisit => !IsFollowUp;
    public string VisitTypeLabel => IsFollowUp ? "Follow-Up" : "First Visit";
    public string VisitTypeBadgeKey => IsFollowUp ? "CONFIRMED" : "IN_CLINIC";
    public bool HasEpisodeFirstVisit => EpisodeFirstVisit is not null;
    public bool HasEpisodeFollowUps => EpisodeFollowUps.Count > 0;
    public bool ShowEpisodeCard => HasEpisodeFirstVisit || HasEpisodeFollowUps;
    public bool ShowEpisodeRootPicker => IsDraft && IsFollowUp && EpisodeRootOptions.Count > 1;
    public string EpisodeCardTitle => IsFollowUp
        ? "Visit History (First Visit & Follow-Ups)"
        : "Follow-Ups Linked to This Visit";
    public string EpisodeFollowUpsHeading => EpisodeFollowUps.Count == 1
        ? "1 Follow-Up Visit"
        : $"{EpisodeFollowUps.Count} Follow-Up Visits";
    [ObservableProperty] private ClinicTreatmentItem? _selectedCatalogTreatment;
    public ObservableCollection<ClinicTreatmentItem> CatalogTreatments { get; } = [];
    public ObservableCollection<ClinicTreatmentItem> SelectedTreatments { get; } = [];

    // Billing fields (base ConsultationFee strictly separate from SelectedTreatments!)
    [ObservableProperty] private decimal _consultationFee;
    [ObservableProperty] private decimal _treatmentChargeOverride;
    [ObservableProperty] private decimal _medicineCharge;
    [ObservableProperty] private bool _waiveConsultationFee;
    [ObservableProperty] private bool _waiveTreatmentCharge;
    [ObservableProperty] private bool _waiveMedicineCharge;
    [ObservableProperty] private int _discountPercent;
    [ObservableProperty] private decimal _discountAmount;
    [ObservableProperty] private string _paymentStatus = "UNPAID";
    [ObservableProperty] private string _paymentMode = "CASH";

    public decimal TreatmentsTotal => SelectedTreatments.Sum(t => t.Fee);
    public bool IsTreatmentChargeOverridden => !WaiveTreatmentCharge && TreatmentChargeOverride > 0m && Math.Abs(TreatmentChargeOverride - TreatmentsTotal) > 0.009m;
    public decimal EffectiveTreatmentsTotal => WaiveTreatmentCharge
        ? 0m
        : (TreatmentChargeOverride > 0m ? TreatmentChargeOverride : TreatmentsTotal);
    public decimal EffectiveMedicineCharge => WaiveMedicineCharge
        ? 0m
        : (MedicineCharge > 0m ? MedicineCharge : (IsDraft ? MedicinesEstimatedTotal : 0m));
    public decimal EffectiveConsultationFee => WaiveConsultationFee ? 0m : ConsultationFee;
    public decimal GrossSubtotal => Math.Max(0m, EffectiveConsultationFee + EffectiveTreatmentsTotal + EffectiveMedicineCharge);
    public decimal GrandTotal => Math.Max(0m, GrossSubtotal - DiscountAmount);
    public bool HasClinicMedicines => Items.Any(i => i.IsInClinic) || MedicineCharge > 0m;
    public bool IsConsultationFeeEditable => !WaiveConsultationFee;
    public bool IsTreatmentChargeEditable => HasSelectedTreatments && !WaiveTreatmentCharge;
    public bool IsMedicineChargeEditable => HasClinicMedicines && !WaiveMedicineCharge;
    public string ConsultationFeeText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{EffectiveConsultationFee:N2}";
    public string ConsultationFeeBillLabel => WaiveConsultationFee
        ? (IsFollowUp ? "Follow-Up Fee (waived)" : "First Visit Fee (waived)")
        : (IsFollowUp ? "Follow-Up Fee" : "First Visit Fee");
    public string ConsultationFeeLabelColor => WaiveConsultationFee ? ThemeManager.Pick("#94A3B8", "#667B7E") : ThemeManager.Pick("#475569", "#8CA1A4");
    public string ConsultationFeeAmountColor => WaiveConsultationFee ? ThemeManager.Pick("#94A3B8", "#667B7E") : ThemeManager.Pick("#0F172A", "#DCE7E8");
    public string ConsultationFeeHintText => WaiveConsultationFee
        ? (_previousConsultationFee > 0m ? $"Waived ({ScaledMath.CurrencySymbol(CurrencyCode)}{_previousConsultationFee:N2})" : "Waived")
        : "";
    public string MedicineChargeText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{EffectiveMedicineCharge:N2}";
    public string MedicineChargeLabel => WaiveMedicineCharge
        ? "Medicines (waived)"
        : (IsDraft && MedicineCharge <= 0m && HasMedicinesTotal ? "Medicines (auto)" : "Medicines");
    public string MedicineChargeHintText => !HasClinicMedicines
        ? "No clinic medicines added"
        : WaiveMedicineCharge
            ? (HasMedicinesTotal ? $"Waived ({MedicinesEstimatedTotalText} value kept on visit)" : "Waived (kept on visit)")
            : (IsDraft && MedicineCharge <= 0m && HasMedicinesTotal
                ? $"Auto: {MedicinesEstimatedTotalText} (0 = auto)"
                : "0 = auto-calculated");
    public string TreatmentsTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{TreatmentsTotal:N2}";
    public string EffectiveTreatmentsTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{EffectiveTreatmentsTotal:N2}";
    public string TreatmentsChargeLabel => WaiveTreatmentCharge ? "Treatments (waived)" : "Treatments";

    public IReadOnlyList<BillLineVm> TreatmentBillLines
    {
        get
        {
            var sym = ScaledMath.CurrencySymbol(CurrencyCode);
            if (SelectedTreatments.Count == 0)
                return TreatmentChargeOverride > 0m && !WaiveTreatmentCharge
                    ? [new BillLineVm("Treatments (override)", $"{sym}{TreatmentChargeOverride:N2}")]
                    : [];
            if (IsTreatmentChargeOverridden)
                return [new BillLineVm("Treatments (override)", $"{sym}{TreatmentChargeOverride:N2}")];
            return SelectedTreatments
                .Select(t => WaiveTreatmentCharge
                    ? new BillLineVm($"{t.Name} (waived)", $"{sym}0.00", IsMuted: true)
                    : new BillLineVm(t.Name, $"{sym}{t.Fee:N2}"))
                .ToList();
        }
    }

    public IReadOnlyList<BillLineVm> MedicineBillLines
    {
        get
        {
            var sym = ScaledMath.CurrencySymbol(CurrencyCode);
            if (WaiveMedicineCharge)
                return [new BillLineVm("Medicines (waived)", $"{sym}0.00", IsMuted: true)];

            var clinicLines = Items.Where(i => i.IsInClinic && i.LineTotalMinor > 0L).ToList();
            var isManualOverride = MedicineCharge > 0m && Math.Abs(MedicineCharge - MedicinesEstimatedTotal) > 0.009m;
            if (isManualOverride)
                return [new BillLineVm("Medicines (override)", $"{sym}{MedicineCharge:N2}")];

            if (clinicLines.Count == 0)
                return MedicineCharge > 0m
                    ? [new BillLineVm("Medicines", $"{sym}{MedicineCharge:N2}")]
                    : [];

            return clinicLines
                .Select(i => new BillLineVm(
                    $"{i.MedicineName} × {ScaledMath.FormatQuantity(ScaledMath.ToMilliUnits(i.QuantityDispensed), i.Unit)}",
                    $"{sym}{i.LineTotal:N2}"))
                .ToList();
        }
    }
    public string TreatmentsHintText => !HasSelectedTreatments
        ? "No treatments added"
        : WaiveTreatmentCharge
            ? (TreatmentsTotal > 0m ? $"Waived ({TreatmentsTotalText} value kept on visit)" : "Waived (kept on visit)")
            : IsTreatmentChargeOverridden
                ? $"Overrides {TreatmentsTotalText} (0 = auto)"
                : TreatmentsTotal > 0m
                    ? $"Auto: {TreatmentsTotalText} (0 = auto)"
                    : "0 = auto-calculated";
    public string SubtotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{GrossSubtotal:N2}";
    public string DiscountLabel => DiscountPercent > 0 ? $"Discount ({DiscountPercent}%)" : "Discount";
    public string DiscountAmountText => DiscountAmount > 0m ? $"-{ScaledMath.CurrencySymbol(CurrencyCode)}{DiscountAmount:N2}" : $"{ScaledMath.CurrencySymbol(CurrencyCode)}0.00";
    public string DiscountAmountColor => DiscountAmount > 0m ? ThemeManager.Pick("#B45309", "#FCD34D") : ThemeManager.Pick("#64748B", "#8CA1A4");
    public string DiscountHintText => DiscountPercent > 0
        ? $"Saves {ScaledMath.CurrencySymbol(CurrencyCode)}{DiscountAmount:N2} off subtotal."
        : "Whole % (0–100%).";
    public string GrandTotalLabel => string.Equals(PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase)
        ? "Total Paid"
        : string.Equals(PaymentStatus, "WAIVED", StringComparison.OrdinalIgnoreCase)
            ? "Total Waived"
            : "Total Payable";
    public string GrandTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{GrandTotal:N2}";
    public bool HasSelectedTreatments => SelectedTreatments.Count > 0;
    public long MedicinesEstimatedTotalMinor => Items.Sum(i => i.LineTotalMinor);
    public decimal MedicinesEstimatedTotal => ScaledMath.FromMinorUnits(MedicinesEstimatedTotalMinor);
    public string MedicinesEstimatedTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{MedicinesEstimatedTotal:N2}";
    public bool HasMedicinesTotal => MedicinesEstimatedTotalMinor > 0L;

    public bool IsPaymentModeEnabled => string.Equals(PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase);

    // Prescription picker
    [ObservableProperty] private MedicinePickerOption? _selectedCatalogMedicine;
    [ObservableProperty] private string _medicineSearchText = "";
    [ObservableProperty] private string _customMedicineName = "";

    // Report & addendum
    [ObservableProperty] private string _selectedPaperSize = "A4";
    [ObservableProperty] private string _emailRecipient = "";
    [ObservableProperty] private string _newAddendumText = "";

    public string[] PaymentStatuses { get; } = DomainConstants.ValidPaymentStatuses;
    public string[] PaymentModes { get; } = DomainConstants.ValidPaymentModes;
    public string[] PaperSizes { get; } = DomainConstants.ValidPaperSizes;

    // Tab & patient history context
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _patientAllergies = "";
    [ObservableProperty] private string _patientChronicConditions = "";
    [ObservableProperty] private string _patientMedicalNotes = "";

    public bool HasPatientAllergies => !string.IsNullOrWhiteSpace(PatientAllergies);
    public bool HasPatientChronicConditions => !string.IsNullOrWhiteSpace(PatientChronicConditions);
    public string PatientAllergyBadgeText => $"Allergy: {PatientAllergies.Trim()}";
    public string PatientChronicBadgeText => $"Chronic: {PatientChronicConditions.Trim()}";

    partial void OnPatientAllergiesChanged(string value)
    {
        OnPropertyChanged(nameof(HasPatientAllergies));
        OnPropertyChanged(nameof(PatientAllergyBadgeText));
    }

    partial void OnPatientChronicConditionsChanged(string value)
    {
        OnPropertyChanged(nameof(HasPatientChronicConditions));
        OnPropertyChanged(nameof(PatientChronicBadgeText));
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        NotifyFooterNavigation();
        if (value == 1 && IsDraft && string.IsNullOrWhiteSpace(ChiefComplaint))
            FocusChiefComplaintRequested?.Invoke();
    }

    partial void OnIsDraftChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHeaderFinishButton));
        OnPropertyChanged(nameof(ShowFooterFinishButtons));
        OnPropertyChanged(nameof(CanRepeatLastRx));
    }

    public bool ShowHeaderFinishButton => IsDraft && SelectedTabIndex != 3;
    public bool ShowFooterBar => SelectedTabIndex is >= 0 and <= 3;
    public bool CanGoPrevTab => SelectedTabIndex is >= 1 and <= 3;
    public bool CanGoNextTab => SelectedTabIndex is >= 0 and <= 2;
    public bool ShowFooterFinishButtons => SelectedTabIndex == 3 && IsDraft;
    public string PrevTabLabel => SelectedTabIndex switch
    {
        1 => "← History",
        2 => "← Checkup",
        3 => "← Medicines & Treatments",
        _ => ""
    };
    public string NextTabLabel => SelectedTabIndex switch
    {
        0 => "Next: Checkup →",
        1 => "Next: Medicines & Treatments →",
        2 => "Next: Payment →",
        _ => ""
    };

    private void NotifyFooterNavigation()
    {
        OnPropertyChanged(nameof(ShowHeaderFinishButton));
        OnPropertyChanged(nameof(ShowFooterBar));
        OnPropertyChanged(nameof(CanGoPrevTab));
        OnPropertyChanged(nameof(CanGoNextTab));
        OnPropertyChanged(nameof(ShowFooterFinishButtons));
        OnPropertyChanged(nameof(PrevTabLabel));
        OnPropertyChanged(nameof(NextTabLabel));
    }

    public ObservableCollection<MedicinePickerOption> CatalogMedicines { get; } = [];
    public ObservableCollection<string> ExternalMedicineOptions { get; } = [];
    public ObservableCollection<PrescriptionLineVm> Items { get; } = [];
    public ObservableCollection<ConsultationAddendum> Addendums { get; } = [];
    public ObservableCollection<ClinicalReport> Reports { get; } = [];
    public ObservableCollection<PatientConsultationDetailVm> PatientHistory { get; } = [];
    public ObservableCollection<PrescriptionTemplate> PrescriptionTemplates { get; } = [];

    private PatientConsultationDetailVm? LastPrescriptionVisit =>
        PatientHistory.FirstOrDefault(v => v.Prescriptions.Count > 0);
    public bool CanRepeatLastRx => IsDraft && LastPrescriptionVisit is not null;
    public bool HasPrescriptionTemplates => PrescriptionTemplates.Count > 0;

    public event Func<Task>? BackRequested;
    public event Func<PdfPreviewRequest, Task>? PreviewRequested;
    public event Action? FocusChiefComplaintRequested;
    public string FollowUpNotesTabHeader => Addendums.Count > 0 ? $"Follow-up Notes ({Addendums.Count})" : "Follow-up Notes";

    public event Func<string, PrescriptionLineVm, bool, IReadOnlyList<MedicinePickerOption>, IReadOnlyList<string>, string, Task<PrescriptionLineVm?>>? MedicineEntryRequested;

    public ConsultationViewModel(IConsultationService consultations, IInventoryService inventory, IReportPdfService reports, IPatientService patients, IFileDialogService dialogs, ISettingsService settings, ITreatmentService treatments)
    {
        _consultations = consultations;
        _inventory = inventory;
        _reports = reports;
        _patients = patients;
        _dialogs = dialogs;
        _settings = settings;
        _treatments = treatments;

        PropertyChanged += OnDraftPropertyChanged;
        Items.CollectionChanged += OnDraftCollectionChanged;
        SelectedTreatments.CollectionChanged += OnDraftCollectionChanged;
        Addendums.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FollowUpNotesTabHeader));
    }

    private void OnDraftPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null) return;
        if (IsFinalized && AutoSavePaymentProperties.Contains(e.PropertyName))
            SchedulePaymentAutoSave();
        else if (!IsFinalized && AutoSaveDraftProperties.Contains(e.PropertyName))
            ScheduleAutoSave();
    }

    private void OnDraftCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, Items))
        {
            SyncItemSubscriptions();
            OnMedicinesPricingUpdated();
        }
        ScheduleAutoSave();
    }

    private void OnPrescriptionLinePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PrescriptionLineVm.LineTotalMinor) or nameof(PrescriptionLineVm.UnitPrice) or nameof(PrescriptionLineVm.CurrencySymbol))
            OnMedicinesPricingUpdated();
        if (e.PropertyName is not null && AutoSaveItemProperties.Contains(e.PropertyName))
            ScheduleAutoSave();
    }

    private void SyncItemSubscriptions()
    {
        foreach (var prev in _subscribedItems)
            prev.PropertyChanged -= OnPrescriptionLinePropertyChanged;
        _subscribedItems.Clear();

        foreach (var item in Items)
        {
            item.PropertyChanged += OnPrescriptionLinePropertyChanged;
            _subscribedItems.Add(item);
        }
    }

    private void ScheduleAutoSave()
    {
        if (_suppressAutoSave || !ConsultationId.HasValue || IsFinalized)
            return;

        _hasPendingAutoSave = true;
        AutoSaveStatus = "Saving draft…";

        var oldCts = _autoSaveCts;
        _autoSaveCts = new CancellationTokenSource();
        oldCts?.Cancel();
        oldCts?.Dispose();

        var token = _autoSaveCts.Token;
        _ = DebouncedAutoSaveAsync(token);
    }

    private async Task DebouncedAutoSaveAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(AutoSaveDebounce, ct);
            await SaveDraftCoreAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer edit or flushed explicitly.
        }
    }

    private async Task SaveDraftCoreAsync(CancellationToken ct)
    {
        await _autoSaveGate.WaitAsync(ct);
        try
        {
            if (!_hasPendingAutoSave || !ConsultationId.HasValue || IsFinalized)
                return;

            var id = ConsultationId.Value;
            var cmd = BuildCommand(allowPayment: false);
            _hasPendingAutoSave = false;

            var res = await _consultations.SaveDraftAsync(id, cmd, ct);
            if (!res.IsSuccess)
            {
                _hasPendingAutoSave = true;
                if (ConsultationId == id && !IsFinalized)
                {
                    AutoSaveStatus = "Auto-save failed";
                    SetError($"Draft auto-save failed: {res.Error!.Message}");
                }
                return;
            }

            if (ConsultationId == id && !IsFinalized)
                AutoSaveStatus = _hasPendingAutoSave ? "Saving draft…" : $"Draft saved {DateTime.Now:hh:mm tt}";
        }
        catch (OperationCanceledException)
        {
            // Keep pending state intact so the next save or flush persists it.
        }
        catch (Exception ex)
        {
            _hasPendingAutoSave = true;
            if (ConsultationId.HasValue && !IsFinalized)
            {
                AutoSaveStatus = "Auto-save failed";
                SetError(FriendlyErrors.DescribeAndLog(ex, "saving the draft"));
            }
        }
        finally
        {
            _autoSaveGate.Release();
        }
    }

    private void CancelPendingTimer()
    {
        var oldCts = _autoSaveCts;
        _autoSaveCts = null;
        oldCts?.Cancel();
        oldCts?.Dispose();
    }

    private void SchedulePaymentAutoSave()
    {
        if (_suppressAutoSave || !ConsultationId.HasValue || !IsFinalized)
            return;

        _hasPendingPaymentSave = true;
        PaymentSaveStatus = "Saving…";

        var oldCts = _autoSaveCts;
        _autoSaveCts = new CancellationTokenSource();
        oldCts?.Cancel();
        oldCts?.Dispose();

        var token = _autoSaveCts.Token;
        _ = DebouncedPaymentSaveAsync(token);
    }

    private async Task DebouncedPaymentSaveAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(AutoSaveDebounce, ct);
            await SavePaymentCoreAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer edit or flushed explicitly.
        }
    }

    private async Task SavePaymentCoreAsync(CancellationToken ct)
    {
        await _autoSaveGate.WaitAsync(ct);
        try
        {
            if (!_hasPendingPaymentSave || !ConsultationId.HasValue || !IsFinalized)
                return;

            var id = ConsultationId.Value;
            var status = PaymentStatus;
            var mode = status == "PAID" ? PaymentMode : null;
            var consultTotal = ConsultationFee + EffectiveTreatmentsTotal;
            var med = WaiveMedicineCharge ? 0m : MedicineCharge;
            var disc = DiscountAmount;
            var treatmentDrafts = BuildEffectiveTreatmentDrafts();
            _hasPendingPaymentSave = false;

            var res = await _consultations.UpdatePaymentAsync(id, status, mode, consultTotal, med, disc, ct, treatmentDrafts);
            if (!res.IsSuccess)
            {
                _hasPendingPaymentSave = true;
                if (ConsultationId == id && IsFinalized)
                {
                    PaymentSaveStatus = "Save failed";
                    SetError($"Payment auto-save failed: {res.Error!.Message}");
                }
                return;
            }

            if (ConsultationId == id && IsFinalized)
                PaymentSaveStatus = _hasPendingPaymentSave ? "Saving…" : $"Saved {DateTime.Now:hh:mm tt}";
        }
        catch (OperationCanceledException)
        {
            // Keep pending state intact so the next save or flush persists it.
        }
        catch (Exception ex)
        {
            _hasPendingPaymentSave = true;
            if (ConsultationId.HasValue && IsFinalized)
            {
                PaymentSaveStatus = "Save failed";
                SetError(FriendlyErrors.DescribeAndLog(ex, "saving payment details"));
            }
        }
        finally
        {
            _autoSaveGate.Release();
        }
    }

    public async Task FlushPendingDraftAsync()
    {
        CancelPendingTimer();
        if (_hasPendingAutoSave && ConsultationId.HasValue && !IsFinalized)
            await SaveDraftCoreAsync(CancellationToken.None);
        else if (_hasPendingPaymentSave && ConsultationId.HasValue && IsFinalized)
            await SavePaymentCoreAsync(CancellationToken.None);
        else
        {
            await _autoSaveGate.WaitAsync();
            _autoSaveGate.Release();
        }
    }

    private async Task CancelAndDrainAutoSaveAsync()
    {
        CancelPendingTimer();
        _hasPendingAutoSave = false;
        _hasPendingPaymentSave = false;
        await _autoSaveGate.WaitAsync();
        _autoSaveGate.Release();
    }

    partial void OnPaymentStatusChanged(string value)
    {
        OnPropertyChanged(nameof(IsPaymentModeEnabled));
        OnPropertyChanged(nameof(GrandTotalLabel));
    }
    partial void OnConsultationFeeChanged(decimal value)
    {
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnTreatmentChargeOverrideChanged(decimal value)
    {
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnMedicineChargeChanged(decimal value)
    {
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnWaiveConsultationFeeChanged(bool value)
    {
        if (!_suppressAutoSave)
        {
            if (value)
            {
                if (ConsultationFee > 0m)
                    _previousConsultationFee = ConsultationFee;
                ConsultationFee = 0m;
            }
            else if (ConsultationFee <= 0m && _previousConsultationFee > 0m)
            {
                ConsultationFee = _previousConsultationFee;
            }
        }
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnWaiveTreatmentChargeChanged(bool value)
    {
        if (!_suppressAutoSave)
        {
            if (value)
            {
                if (TreatmentChargeOverride > 0m)
                    _previousTreatmentChargeOverride = TreatmentChargeOverride;
                TreatmentChargeOverride = 0m;
            }
            else if (TreatmentChargeOverride <= 0m && _previousTreatmentChargeOverride > 0m)
            {
                TreatmentChargeOverride = _previousTreatmentChargeOverride;
            }
        }
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnWaiveMedicineChargeChanged(bool value)
    {
        if (!_suppressAutoSave)
        {
            if (value)
            {
                if (MedicineCharge > 0m)
                    _previousMedicineCharge = MedicineCharge;
                MedicineCharge = 0m;
            }
            else if (MedicineCharge <= 0m)
            {
                if (_previousMedicineCharge > 0m)
                    MedicineCharge = _previousMedicineCharge;
                else if (IsFinalized && MedicinesEstimatedTotal > 0m)
                    MedicineCharge = MedicinesEstimatedTotal;
                _previousMedicineCharge = 0m;
            }
        }
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnDiscountPercentChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, 100);
        if (clamped != value)
        {
            DiscountPercent = clamped;
            return;
        }
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }
    partial void OnDiscountAmountChanged(decimal value) => NotifyBillingTotals();

    private void RecalculateDiscountFromPercent()
    {
        if (_suppressAutoSave)
            return;
        var pct = Math.Clamp(DiscountPercent, 0, 100);
        DiscountAmount = Math.Round(GrossSubtotal * pct / 100m, 2, MidpointRounding.AwayFromZero);
    }

    private void NotifyBillingTotals()
    {
        OnPropertyChanged(nameof(TreatmentsTotal));
        OnPropertyChanged(nameof(EffectiveConsultationFee));
        OnPropertyChanged(nameof(IsConsultationFeeEditable));
        OnPropertyChanged(nameof(EffectiveTreatmentsTotal));
        OnPropertyChanged(nameof(IsTreatmentChargeEditable));
        OnPropertyChanged(nameof(IsTreatmentChargeOverridden));
        OnPropertyChanged(nameof(EffectiveMedicineCharge));
        OnPropertyChanged(nameof(IsMedicineChargeEditable));
        OnPropertyChanged(nameof(GrossSubtotal));
        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(ConsultationFeeText));
        OnPropertyChanged(nameof(ConsultationFeeBillLabel));
        OnPropertyChanged(nameof(ConsultationFeeLabelColor));
        OnPropertyChanged(nameof(ConsultationFeeAmountColor));
        OnPropertyChanged(nameof(ConsultationFeeHintText));
        OnPropertyChanged(nameof(MedicineChargeText));
        OnPropertyChanged(nameof(MedicineChargeLabel));
        OnPropertyChanged(nameof(MedicineChargeHintText));
        OnPropertyChanged(nameof(TreatmentsTotalText));
        OnPropertyChanged(nameof(EffectiveTreatmentsTotalText));
        OnPropertyChanged(nameof(TreatmentsChargeLabel));
        OnPropertyChanged(nameof(TreatmentsHintText));
        OnPropertyChanged(nameof(SubtotalText));
        OnPropertyChanged(nameof(DiscountLabel));
        OnPropertyChanged(nameof(DiscountAmountText));
        OnPropertyChanged(nameof(DiscountAmountColor));
        OnPropertyChanged(nameof(DiscountHintText));
        OnPropertyChanged(nameof(GrandTotalLabel));
        OnPropertyChanged(nameof(GrandTotalText));
        OnPropertyChanged(nameof(HasSelectedTreatments));
        OnPropertyChanged(nameof(HasClinicMedicines));
        OnPropertyChanged(nameof(MedicinesEstimatedTotal));
        OnPropertyChanged(nameof(MedicinesEstimatedTotalText));
        OnPropertyChanged(nameof(HasMedicinesTotal));
        OnPropertyChanged(nameof(TreatmentBillLines));
        OnPropertyChanged(nameof(MedicineBillLines));
    }

    private void OnMedicinesPricingUpdated()
    {
        if (!_suppressAutoSave && IsDraft && MedicineCharge <= 0m)
            RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }

    partial void OnFollowUpModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsFollowUpRelative));
        OnPropertyChanged(nameof(IsFollowUpSpecificDate));
        UpdateFollowUpPreview();
    }

    partial void OnFollowUpAmountChanged(int value) => UpdateFollowUpPreview();
    partial void OnFollowUpDateValueChanged(DateTime? value) => UpdateFollowUpPreview();

    [RelayCommand]
    public async Task GoBackAsync()
    {
        await FlushPendingDraftAsync();
        if (BackRequested != null) await BackRequested();
    }

    public async Task OpenAppointmentAsync(Guid appointmentId, int initialTabIndex = 0)
    {
        try
        {
            await FlushPendingDraftAsync();
            SelectedTabIndex = initialTabIndex;
            await LoadTreatmentsCatalogAsync();
            await LoadCatalogAsync();

            var res = await _consultations.GetOrCreateDraftAsync(appointmentId);
            if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
            await PopulateFromConsultationAsync(res.Value!);
            if (IsDraft && SelectedTabIndex == 1 && string.IsNullOrWhiteSpace(ChiefComplaint))
                FocusChiefComplaintRequested?.Invoke();
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "opening the consultation"));
        }
    }

    private async Task LoadCatalogAsync()
    {
        var meds = await _inventory.SearchMedicinesAsync(null, null, false);
        CatalogMedicines.Clear();
        foreach (var m in meds)
        {
            var st = StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli);
            var qtyText = ScaledMath.FormatQuantity(m.CurrentQuantityMilli, m.BaseUnit);
            var label = $"{m.GenericName} [{StockStatus.ToDisplayLabel(st)}: {qtyText}]";
            CatalogMedicines.Add(new MedicinePickerOption(
                m.Id, label, m.GenericName, m.BaseUnit,
                m.UnitPriceMinor.HasValue ? ScaledMath.FromMinorUnits(m.UnitPriceMinor.Value) : 0m,
                st,
                ScaledMath.FromMilliUnits(m.CurrentQuantityMilli)));
        }

        await LoadPrescriptionTemplatesAsync();

        var hidden = await LoadHiddenExternalMedicinesAsync();
        IsEmailConfigured = await DesktopShell.IsSmtpConfiguredAsync(_settings);
        var catalogNames = CatalogMedicines
            .Select(m => m.GenericName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        ExternalMedicineOptions.Clear();
        foreach (var ext in await _consultations.GetExternalMedicineNamesAsync())
        {
            if (!hidden.Contains(ext) && !catalogNames.Contains(ext))
                ExternalMedicineOptions.Add(ext);
        }
    }

    private async Task<HashSet<string>> LoadHiddenExternalMedicinesAsync()
    {
        var raw = await _settings.GetAsync(SettingsKeys.HiddenExternalMedicines, "");
        if (string.IsNullOrWhiteSpace(raw))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var list = System.Text.Json.JsonSerializer.Deserialize<List<string>>(raw);
            return list is null
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(list.Where(s => !string.IsNullOrWhiteSpace(s)), StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public async Task RememberExternalMedicineAsync(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return;

        if (!ExternalMedicineOptions.Any(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase)))
            ExternalMedicineOptions.Add(trimmed);

        var hidden = await LoadHiddenExternalMedicinesAsync();
        if (hidden.Remove(trimmed))
        {
            await _settings.SaveAsync(new Dictionary<string, string>
            {
                [SettingsKeys.HiddenExternalMedicines] = System.Text.Json.JsonSerializer.Serialize(hidden.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList())
            });
        }
    }

    public async Task HideExternalMedicineAsync(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return;

        var existing = ExternalMedicineOptions.FirstOrDefault(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            ExternalMedicineOptions.Remove(existing);

        var hidden = await LoadHiddenExternalMedicinesAsync();
        if (hidden.Add(trimmed))
        {
            await _settings.SaveAsync(new Dictionary<string, string>
            {
                [SettingsKeys.HiddenExternalMedicines] = System.Text.Json.JsonSerializer.Serialize(hidden.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList())
            });
        }
    }

    private async Task PopulateFromConsultationAsync(Consultation c)
    {
        _suppressAutoSave = true;
        CancelPendingTimer();
        _hasPendingAutoSave = false;
        _hasPendingPaymentSave = false;
        _previousMedicineCharge = 0m;
        _previousTreatmentChargeOverride = 0m;
        _previousConsultationFee = 0m;
        try
        {
        ConsultationId = c.Id;
        ConsultationStatus = c.Status;
        IsFinalized = c.Status == "FINALIZED";
        IsDraft = !IsFinalized;
        AutoSaveStatus = IsDraft ? "Auto-save on" : "";
        PaymentSaveStatus = IsFinalized ? "Auto-save on" : "";
        CurrencyCode = c.CurrencyCode ?? "INR";

        var patientRes = await _patients.GetByIdAsync(c.PatientId);
        Patient? patient = null;
        if (patientRes.IsSuccess)
        {
            patient = patientRes.Value!;
            var ageText = PatientsViewModel.FormatAgeAtDate(patient.DateOfBirth, patient.IsDobEstimated, DateOnly.FromDateTime(DateTime.Now));
            var sexLabel = string.IsNullOrWhiteSpace(patient.Sex)
                ? ""
                : char.ToUpperInvariant(patient.Sex[0]) + patient.Sex[1..].ToLowerInvariant();
            var meta = string.Join(", ", new[] { ageText, sexLabel }.Where(s => !string.IsNullOrWhiteSpace(s)));
            PatientHeader = string.IsNullOrWhiteSpace(meta)
                ? $"{patient.PatientCode} — {patient.FullName}"
                : $"{patient.PatientCode} — {patient.FullName} • {meta}";
            PatientAllergies = patient.Allergies ?? "";
            PatientChronicConditions = patient.ChronicConditions ?? "";
            PatientMedicalNotes = patient.MedicalNotes ?? "";
            if (string.IsNullOrWhiteSpace(EmailRecipient)) EmailRecipient = patient.Email ?? "";
        }
        else
        {
            PatientAllergies = PatientChronicConditions = PatientMedicalNotes = "";
        }

        await LoadPatientHistoryAsync(c.PatientId, c.Id, patient);

        VisitType = string.Equals(c.VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase) ? "FOLLOW_UP" : "FIRST_VISIT";
        FollowUpOfConsultationId = VisitType == "FOLLOW_UP" ? c.FollowUpOfConsultationId : null;
        if (VisitType == "FOLLOW_UP" && FollowUpOfConsultationId is null && EpisodeRootOptions.Count > 0)
            FollowUpOfConsultationId = EpisodeRootOptions[0].ConsultationId;
        RefreshEpisodeView();
        NotifyVisitTypeState();

        ParseVitals(c.VitalsJson);
        ChiefComplaint = c.ChiefComplaint ?? "";
        DiagnosisSummary = c.DiagnosisSummary ?? "";
        ClinicalNotes = c.ClinicalNotes ?? "";

        if (DateTime.TryParse(c.FollowUpDate, out var fu))
        {
            FollowUpMode = "Specific Date";
            FollowUpDateValue = fu;
        }
        else
        {
            FollowUpMode = "None";
            FollowUpDateValue = null;
        }
        UpdateFollowUpPreview();

        SelectedTreatments.Clear();
        WaiveTreatmentCharge = false;
        WaiveConsultationFee = false;
        TreatmentChargeOverride = 0m;
        if (c.Treatments.Count > 0)
        {
            var orderedTreatments = c.Treatments.OrderBy(x => x.CreatedAt).ToList();
            var catalogMatches = orderedTreatments
                .Select(t => (Row: t, Catalog: t.TreatmentId.HasValue ? CatalogTreatments.FirstOrDefault(ct => ct.Id == t.TreatmentId.Value) : null))
                .ToList();
            var looksWaived = orderedTreatments.All(t => t.FeeSnapshotMinor == 0)
                && catalogMatches.Any(x => x.Catalog is { Fee: > 0m });
            WaiveTreatmentCharge = looksWaived;

            foreach (var (t, catalog) in catalogMatches)
            {
                var fee = looksWaived && catalog is not null
                    ? catalog.Fee
                    : ScaledMath.FromMinorUnits(t.FeeSnapshotMinor);
                SelectedTreatments.Add(new ClinicTreatmentItem(t.NameSnapshot, fee, t.TreatmentId));
            }
        }
        else if (!string.IsNullOrWhiteSpace(c.TreatmentsJson))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<List<ClinicTreatmentItem>>(c.TreatmentsJson);
                if (saved != null)
                {
                    foreach (var t in saved) SelectedTreatments.Add(t);
                }
            }
            catch { }
        }

        var combinedConsultMinor = c.ConsultationFeeMinor ?? 0;
        var combinedConsult = ScaledMath.FromMinorUnits(combinedConsultMinor);
        ConsultationFee = Math.Max(0m, combinedConsult - EffectiveTreatmentsTotal);
        if (IsDraft && !c.ConsultationFeeMinor.HasValue)
        {
            var suggestedFee = IsFollowUp ? FollowUpConsultationFee : DefaultConsultationFee;
            ConsultationFee = suggestedFee;
            WaiveConsultationFee = IsFollowUp && suggestedFee == 0m && DefaultConsultationFee > 0m;
        }
        NotifyBillingTotals();
        WaiveMedicineCharge = c.MedicineChargeMinor.HasValue && c.MedicineChargeMinor.Value == 0L;
        MedicineCharge = c.MedicineChargeMinor.HasValue ? ScaledMath.FromMinorUnits(c.MedicineChargeMinor.Value) : 0m;
        DiscountAmount = ScaledMath.FromMinorUnits(c.DiscountAmountMinor);
        PaymentStatus = c.PaymentStatus;
        PaymentMode = c.PaymentMode ?? "CASH";
        OnPropertyChanged(nameof(IsPaymentModeEnabled));

        Items.Clear();
        foreach (var item in c.PrescriptionItems)
        {
            var hasReversal = item.StockTransactions.Any(t => t.TxType == "RETURN_REVERSAL");
            var hasUndo = item.StockTransactions.Any(t => t.TxType == "MANUAL_ADJUSTMENT_OUT");
            var isReturned = hasReversal && !hasUndo;
            var unitPrice = item.UnitPriceSnapshotMinor.HasValue
                ? ScaledMath.FromMinorUnits(item.UnitPriceSnapshotMinor.Value)
                : (item.MedicineId.HasValue
                    ? CatalogMedicines.FirstOrDefault(m => m.Id == item.MedicineId.Value)?.UnitPrice ?? 0m
                    : 0m);
            var vm = new PrescriptionLineVm
            {
                SuppressAutoQty = true,
                Id = item.Id,
                MedicineId = item.MedicineId,
                MedicineName = item.MedicineNameSnapshot,
                Unit = item.UnitSnapshot,
                DispensingSource = item.DispensingSource,
                Dosage = item.Dosage ?? "",
                Frequency = NormalizeFrequency(item.Frequency),
                Route = NormalizeRoute(item.Route),
                Duration = string.IsNullOrWhiteSpace(item.Duration) ? "5 days" : item.Duration,
                Instructions = item.Instructions ?? "",
                QuantityPrescribed = ScaledMath.FromMilliUnits(item.QuantityPrescribedMilli),
                QuantityDispensed = ScaledMath.FromMilliUnits(item.QuantityDispensedMilli),
                UnitPrice = unitPrice,
                CurrencySymbol = ScaledMath.CurrencySymbol(CurrencyCode),
                StockDeducted = item.StockDeducted,
                HasReturnReversal = hasReversal,
                StockReturned = isReturned,
                StockBadge = item.DispensingSource == "EXTERNAL_PHARMACY"
                    ? "Pharmacy"
                    : isReturned
                        ? "Returned to Stock"
                        : hasReversal && hasUndo
                            ? "Deducted (Return Undone)"
                            : item.StockDeducted
                                ? "Deducted"
                                : "In Stock"
            };
            vm.SuppressAutoQty = false;
            Items.Add(vm);
        }

        Addendums.Clear();
        foreach (var a in c.Addendums.OrderBy(x => x.CreatedAt)) Addendums.Add(a);

        var loadedGross = Math.Max(0m, ConsultationFee + EffectiveTreatmentsTotal + EffectiveMedicineCharge);
        DiscountPercent = loadedGross > 0m && DiscountAmount > 0m
            ? Math.Clamp((int)Math.Round(DiscountAmount * 100m / loadedGross, 0, MidpointRounding.AwayFromZero), 0, 100)
            : 0;

        Reports.Clear();
        var rpts = await _reports.GetByConsultationAsync(c.Id);
        foreach (var r in rpts) Reports.Add(r);
        }
        finally
        {
            SyncItemSubscriptions();
            NotifyBillingTotals();
            _suppressAutoSave = false;
        }
    }

    private Patient? _loadedPatient;

    partial void OnVisitTypeChanged(string value)
    {
        NotifyVisitTypeState();
        RefreshEpisodeView();
    }

    partial void OnFollowUpOfConsultationIdChanged(Guid? value)
    {
        var match = EpisodeRootOptions.FirstOrDefault(x => x.ConsultationId == value);
        if (!ReferenceEquals(SelectedEpisodeRootOption, match))
            SelectedEpisodeRootOption = match;
        RefreshEpisodeView();
    }

    partial void OnSelectedEpisodeRootOptionChanged(EpisodeRootOption? value)
    {
        if (_suppressAutoSave) return;
        if (value is not null && FollowUpOfConsultationId != value.ConsultationId)
            FollowUpOfConsultationId = value.ConsultationId;
    }

    private void NotifyVisitTypeState()
    {
        OnPropertyChanged(nameof(IsFollowUp));
        OnPropertyChanged(nameof(IsFirstVisit));
        OnPropertyChanged(nameof(VisitTypeLabel));
        OnPropertyChanged(nameof(VisitTypeBadgeKey));
        OnPropertyChanged(nameof(ConsultationFeeBillLabel));
        OnPropertyChanged(nameof(EpisodeCardTitle));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));
    }

    [RelayCommand]
    public void SetVisitType(string mode)
    {
        if (IsFinalized) return;
        var next = string.Equals(mode, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase) ? "FOLLOW_UP" : "FIRST_VISIT";
        if (VisitType == next) return;

        VisitType = next;
        if (next == "FOLLOW_UP")
        {
            if (FollowUpOfConsultationId is null && EpisodeRootOptions.Count > 0)
                FollowUpOfConsultationId = EpisodeRootOptions[0].ConsultationId;
            WaiveConsultationFee = FollowUpConsultationFee == 0m && DefaultConsultationFee > 0m;
            ConsultationFee = FollowUpConsultationFee;
        }
        else
        {
            FollowUpOfConsultationId = null;
            WaiveConsultationFee = false;
            ConsultationFee = DefaultConsultationFee;
        }
        NotifyBillingTotals();
        RefreshEpisodeView();
    }

    [RelayCommand]
    public void ViewAllHistory() => SelectedTabIndex = 0;

    [RelayCommand]
    public void GoToTab(string indexText)
    {
        if (int.TryParse(indexText, out var idx) && idx is >= 0 and <= 4)
            SelectedTabIndex = idx;
    }

    [RelayCommand]
    public void GoPrevTab()
    {
        if (CanGoPrevTab)
            SelectedTabIndex -= 1;
    }

    [RelayCommand]
    public void GoNextTab()
    {
        if (CanGoNextTab)
            SelectedTabIndex += 1;
    }

    [RelayCommand]
    public void RepeatLastRx()
    {
        if (!IsDraft) return;
        if (LastPrescriptionVisit is { } last)
            CopyMedicinesFromVisit(last);
    }

    private async Task LoadPrescriptionTemplatesAsync()
    {
        PrescriptionTemplates.Clear();
        var raw = await _settings.GetAsync(SettingsKeys.PrescriptionTemplatesJson, "");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<PrescriptionTemplate>>(raw);
                if (list is not null)
                {
                    foreach (var t in list.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
                        PrescriptionTemplates.Add(t);
                }
            }
            catch { }
        }
        OnPropertyChanged(nameof(HasPrescriptionTemplates));
    }

    private Task PersistPrescriptionTemplatesAsync()
        => _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.PrescriptionTemplatesJson] = JsonSerializer.Serialize(PrescriptionTemplates.ToList())
        });

    public void ApplyPrescriptionTemplate(PrescriptionTemplate template)
    {
        if (IsFinalized || template is null) return;

        if (string.IsNullOrWhiteSpace(DiagnosisSummary) && !string.IsNullOrWhiteSpace(template.Diagnosis))
            DiagnosisSummary = template.Diagnosis;

        var added = 0;
        foreach (var src in template.Medicines)
        {
            if (Items.Any(i => string.Equals(i.MedicineName, src.MedicineName, StringComparison.OrdinalIgnoreCase)))
                continue;

            var catalogMatch = CatalogMedicines.FirstOrDefault(m =>
                string.Equals(m.GenericName, src.MedicineName, StringComparison.OrdinalIgnoreCase));
            var isClinic = src.DispensingSource != "EXTERNAL_PHARMACY"
                           && catalogMatch is not null
                           && catalogMatch.AvailableQuantity > 0m;

            var vm = new PrescriptionLineVm
            {
                SuppressAutoQty = true,
                MedicineId = isClinic ? catalogMatch!.Id : null,
                MedicineName = isClinic ? catalogMatch!.GenericName : src.MedicineName,
                Unit = isClinic ? catalogMatch!.BaseUnit : src.Unit,
                DispensingSource = isClinic ? "IN_CLINIC" : "EXTERNAL_PHARMACY",
                Dosage = src.Dosage ?? "",
                Frequency = src.Frequency ?? "",
                Route = src.Route ?? "",
                Duration = src.Duration ?? "",
                Instructions = src.Instructions ?? "",
                QuantityPrescribed = Math.Max(1m, src.QuantityPrescribed),
                QuantityDispensed = isClinic ? Math.Min(Math.Max(1m, src.QuantityPrescribed), catalogMatch!.AvailableQuantity) : 0m,
                UnitPrice = isClinic ? catalogMatch!.UnitPrice : 0m,
                CurrencySymbol = ScaledMath.CurrencySymbol(CurrencyCode),
                StockBadge = isClinic ? $"{StockStatus.ToDisplayLabel(catalogMatch!.StockStatus)} • {catalogMatch.BaseUnit}" : "Pharmacy"
            };
            vm.SuppressAutoQty = false;
            Items.Add(vm);
            added++;
        }

        SetInfo(added > 0
            ? $"Applied '{template.Name}' ({added} medicine{(added == 1 ? "" : "s")} added)."
            : $"All medicines from '{template.Name}' are already added.");
    }

    public async Task SaveCurrentAsTemplateAsync()
    {
        var name = DiagnosisSummary.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            SetError("Type a diagnosis on 2. Checkup first to name this template.");
            return;
        }
        if (Items.Count == 0)
        {
            SetError("Add at least one medicine before saving a template.");
            return;
        }

        var existing = PrescriptionTemplates.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            PrescriptionTemplates.Remove(existing);

        var tpl = new PrescriptionTemplate(
            name,
            name,
            Items.Select(i => new PrescriptionTemplateMedicine(
                i.MedicineName, i.Unit, i.DispensingSource,
                i.Dosage, i.Frequency, i.Route, i.Duration, i.Instructions,
                Math.Max(1m, i.QuantityPrescribed))).ToList());
        PrescriptionTemplates.Add(tpl);
        OnPropertyChanged(nameof(HasPrescriptionTemplates));
        await PersistPrescriptionTemplatesAsync();
        SetInfo($"Saved template '{name}' ({tpl.Medicines.Count} medicine{(tpl.Medicines.Count == 1 ? "" : "s")}).");
    }

    public async Task DeletePrescriptionTemplateAsync(PrescriptionTemplate template)
    {
        if (PrescriptionTemplates.Remove(template))
        {
            OnPropertyChanged(nameof(HasPrescriptionTemplates));
            await PersistPrescriptionTemplatesAsync();
            SetInfo($"Removed template '{template.Name}'.");
        }
    }

    [RelayCommand]
    public void CopyMedicinesFromVisit(PatientConsultationDetailVm? visit)
    {
        if (IsFinalized || visit is null || visit.Prescriptions.Count == 0) return;

        var rawSource = visit.ConsultationId.HasValue
            ? _patientRawHistory.FirstOrDefault(x => x.Id == visit.ConsultationId.Value)
            : null;
        if (rawSource is null || rawSource.PrescriptionItems.Count == 0) return;

        var added = 0;
        foreach (var src in rawSource.PrescriptionItems)
        {
            if (Items.Any(i => string.Equals(i.MedicineName, src.MedicineNameSnapshot, StringComparison.OrdinalIgnoreCase)))
                continue;

            var catalogMatch = src.MedicineId.HasValue
                ? CatalogMedicines.FirstOrDefault(m => m.Id == src.MedicineId.Value)
                : CatalogMedicines.FirstOrDefault(m => string.Equals(m.GenericName, src.MedicineNameSnapshot, StringComparison.OrdinalIgnoreCase));

            var isClinic = src.DispensingSource != "EXTERNAL_PHARMACY" && catalogMatch is not null;
            var vm = new PrescriptionLineVm
            {
                SuppressAutoQty = true,
                MedicineId = isClinic ? catalogMatch!.Id : null,
                MedicineName = isClinic ? catalogMatch!.GenericName : src.MedicineNameSnapshot,
                Unit = isClinic ? catalogMatch!.BaseUnit : src.UnitSnapshot,
                DispensingSource = isClinic ? "IN_CLINIC" : "EXTERNAL_PHARMACY",
                Dosage = src.Dosage ?? "",
                Frequency = src.Frequency ?? "",
                Route = src.Route ?? "",
                Duration = src.Duration ?? "",
                Instructions = src.Instructions ?? "",
                QuantityPrescribed = ScaledMath.FromMilliUnits(src.QuantityPrescribedMilli),
                QuantityDispensed = isClinic ? ScaledMath.FromMilliUnits(src.QuantityDispensedMilli) : 0m,
                UnitPrice = isClinic ? catalogMatch!.UnitPrice : 0m,
                CurrencySymbol = ScaledMath.CurrencySymbol(CurrencyCode),
                StockBadge = isClinic ? "In Stock" : "Pharmacy"
            };
            vm.SuppressAutoQty = false;
            Items.Add(vm);
            added++;
        }

        if (added > 0)
        {
            SetInfo($"Copied {added} medicine{(added == 1 ? "" : "s")} from {visit.VisitDateLocal}.");
            SelectedTabIndex = 2; // Jump to Medicines tab
        }
        else
        {
            SetInfo("All medicines from that visit are already added.");
        }
    }

    private PatientConsultationDetailVm BuildHistoryDetailVm(Consultation prev, Patient? patient, string? episodeRoleLabel = null)
    {
        var cur = prev.CurrencyCode ?? "INR";
        var netMinor = (prev.ConsultationFeeMinor ?? 0) + (prev.MedicineChargeMinor ?? 0) - prev.DiscountAmountMinor;
        var billing = $"{ScaledMath.FormatMoney(netMinor, cur)} ({prev.PaymentStatus}{(string.IsNullOrWhiteSpace(prev.PaymentMode) ? "" : " • " + prev.PaymentMode)})";

        var rxList = prev.PrescriptionItems.Select(i => new PatientPrescriptionSummary(
            i.MedicineNameSnapshot,
            string.Join(" • ", new[] { i.Dosage, i.Frequency, i.Route, i.Duration }.Where(s => !string.IsNullOrWhiteSpace(s))),
            i.DispensingSource == "EXTERNAL_PHARMACY" ? "EXTERNAL" : "IN CLINIC",
            ScaledMath.FormatQuantity(i.QuantityPrescribedMilli, i.UnitSnapshot),
            string.IsNullOrWhiteSpace(i.Instructions) ? "—" : i.Instructions)).ToList();

        var addList = prev.Addendums.OrderBy(a => a.CreatedAt).Select(a => new PatientAddendumSummary(
            a.AuthorName,
            TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt"),
            a.NoteText)).ToList();

        return new PatientConsultationDetailVm(
            PatientsViewModel.FormatVisitDateWithAge(prev.FinalizedAt, patient?.DateOfBirth, patient?.IsDobEstimated ?? false),
            string.IsNullOrWhiteSpace(prev.DiagnosisSummary) ? "—" : prev.DiagnosisSummary,
            string.IsNullOrWhiteSpace(prev.ChiefComplaint) ? "—" : prev.ChiefComplaint,
            PatientsViewModel.FormatVitals(prev.VitalsJson),
            string.IsNullOrWhiteSpace(prev.ClinicalNotes) ? "—" : prev.ClinicalNotes,
            string.IsNullOrWhiteSpace(prev.FollowUpDate) ? "—" : prev.FollowUpDate,
            billing,
            prev.PaymentStatus,
            rxList,
            addList,
            prev.AppointmentId,
            prev.Id,
            PatientsViewModel.FormatTreatmentsSummary(prev, cur),
            prev.VisitType,
            prev.FollowUpOfConsultationId,
            episodeRoleLabel);
    }

    private void RefreshEpisodeView()
    {
        EpisodeFirstVisit = null;
        EpisodeFollowUps.Clear();

        Guid? rootId = IsFollowUp ? FollowUpOfConsultationId : (ConsultationId != Guid.Empty ? ConsultationId : null);
        if (rootId.HasValue)
        {
            if (IsFollowUp)
            {
                var root = _patientRawHistory.FirstOrDefault(x => x.Id == rootId.Value);
                if (root is not null)
                    EpisodeFirstVisit = BuildHistoryDetailVm(root, _loadedPatient, "First Visit");
            }

            var linkedFollowUps = _patientRawHistory
                .Where(x => x.FollowUpOfConsultationId == rootId.Value && x.Id != ConsultationId)
                .OrderBy(x => x.FinalizedAt ?? x.CreatedAt)
                .ToList();

            for (var i = 0; i < linkedFollowUps.Count; i++)
                EpisodeFollowUps.Add(BuildHistoryDetailVm(linkedFollowUps[i], _loadedPatient, $"Follow-Up #{i + 1}"));
        }

        OnPropertyChanged(nameof(HasEpisodeFirstVisit));
        OnPropertyChanged(nameof(HasEpisodeFollowUps));
        OnPropertyChanged(nameof(ShowEpisodeCard));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));
        OnPropertyChanged(nameof(EpisodeCardTitle));
        OnPropertyChanged(nameof(EpisodeFollowUpsHeading));
    }

    private async Task LoadPatientHistoryAsync(Guid patientId, Guid currentConsultationId, Patient? patient)
    {
        _loadedPatient = patient;
        _patientRawHistory.Clear();
        PatientHistory.Clear();
        EpisodeRootOptions.Clear();

        var histRes = await _patients.GetHistoryAsync(patientId);
        if (!histRes.IsSuccess) return;

        foreach (var prev in histRes.Value!)
        {
            if (prev.Id == currentConsultationId) continue;
            _patientRawHistory.Add(prev);
            PatientHistory.Add(BuildHistoryDetailVm(prev, patient));
        }

        OnPropertyChanged(nameof(CanRepeatLastRx));

        // Populate root First Visit options (newest first), falling back to any prior visit if legacy rows aren't tagged.
        var rootCandidates = _patientRawHistory
            .Where(x => !string.Equals(x.VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.FinalizedAt ?? x.CreatedAt)
            .ToList();
        if (rootCandidates.Count == 0)
            rootCandidates = _patientRawHistory.OrderByDescending(x => x.FinalizedAt ?? x.CreatedAt).ToList();

        foreach (var r in rootCandidates)
        {
            var dateStr = r.FinalizedAt is not null
                ? TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(r.FinalizedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy")
                : "Visit";
            var diag = string.IsNullOrWhiteSpace(r.DiagnosisSummary) ? "General Visit" : r.DiagnosisSummary;
            EpisodeRootOptions.Add(new EpisodeRootOption(r.Id, $"{dateStr} — {diag}"));
        }
    }

    private SaveConsultationCommand BuildCommand(bool allowPayment) => new(
        SerializeVitals(),
        string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
        string.IsNullOrWhiteSpace(DiagnosisSummary) ? null : DiagnosisSummary.Trim(),
        string.IsNullOrWhiteSpace(ClinicalNotes) ? null : ClinicalNotes.Trim(),
        ComputeFollowUpDate()?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ConsultationFee + EffectiveTreatmentsTotal,
        WaiveMedicineCharge ? 0m : (MedicineCharge > 0 ? MedicineCharge : null),
        DiscountAmount,
        allowPayment ? PaymentStatus : "UNPAID",
        allowPayment && PaymentStatus == "PAID" ? PaymentMode : null,
        Items.Select(i => new PrescriptionItemDraft(
            i.Id, i.MedicineId, i.MedicineName, i.Unit, i.DispensingSource,
            string.IsNullOrWhiteSpace(i.Dosage) ? null : i.Dosage.Trim(),
            string.IsNullOrWhiteSpace(i.Frequency) ? null : i.Frequency.Trim(),
            string.IsNullOrWhiteSpace(i.Route) ? null : i.Route.Trim(),
            string.IsNullOrWhiteSpace(i.Duration) ? null : i.Duration.Trim(),
            string.IsNullOrWhiteSpace(i.Instructions) ? null : i.Instructions.Trim(),
            i.QuantityPrescribed,
            i.DispensingSource == "EXTERNAL_PHARMACY" ? 0 : i.QuantityDispensed)).ToList(),
        TreatmentsJson: null,
        Treatments: BuildEffectiveTreatmentDrafts(),
        VisitType: VisitType,
        FollowUpOfConsultationId: IsFollowUp ? FollowUpOfConsultationId : null);

    private List<ConsultationTreatmentDraft> BuildEffectiveTreatmentDrafts()
    {
        if (SelectedTreatments.Count == 0)
            return [];
        if (WaiveTreatmentCharge)
            return SelectedTreatments.Select(t => new ConsultationTreatmentDraft(t.Id, t.Name, 0m)).ToList();
        if (!IsTreatmentChargeOverridden)
            return SelectedTreatments.Select(t => new ConsultationTreatmentDraft(t.Id, t.Name, t.Fee)).ToList();

        // Distribute the overridden total proportionally so sum(fees) == EffectiveTreatmentsTotal exactly.
        var target = Math.Max(0m, Math.Round(TreatmentChargeOverride, 2));
        var origSum = SelectedTreatments.Sum(t => t.Fee);
        var drafts = new List<ConsultationTreatmentDraft>(SelectedTreatments.Count);
        var allocated = 0m;
        for (var i = 0; i < SelectedTreatments.Count; i++)
        {
            var t = SelectedTreatments[i];
            decimal fee;
            if (i == SelectedTreatments.Count - 1)
                fee = Math.Max(0m, Math.Round(target - allocated, 2));
            else if (origSum > 0m)
                fee = Math.Round(target * (t.Fee / origSum), 2);
            else
                fee = Math.Round(target / SelectedTreatments.Count, 2);
            allocated += fee;
            drafts.Add(new ConsultationTreatmentDraft(t.Id, t.Name, fee));
        }
        return drafts;
    }

    [RelayCommand]
    public async Task DiscardDraftAsync()
    {
        if (!ConsultationId.HasValue || IsFinalized) return;
        var ok = await ConfirmAsync(
            "Discard Draft Consultation?",
            "Discard this draft consultation? Notes and prescription items added so far will be permanently removed.",
            confirmLabel: "Discard Draft",
            cancelLabel: "Keep Editing");
        if (!ok) return;
        await CancelAndDrainAutoSaveAsync();
        var res = await _consultations.DiscardDraftAsync(ConsultationId.Value);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        ConsultationId = null;
        AutoSaveStatus = "";
        Items.Clear();
        SetInfo("Draft discarded.");
    }

    [RelayCommand]
    public Task FinalizeAsync() => FinalizeCoreAsync(openPreview: false);

    [RelayCommand]
    public Task FinalizeAndPrintAsync() => FinalizeCoreAsync(openPreview: true);

    private async Task FinalizeCoreAsync(bool openPreview)
    {
        if (!ConsultationId.HasValue || IsFinalized) return;
        await CancelAndDrainAutoSaveAsync();
        var res = await _consultations.FinalizeAsync(ConsultationId.Value, BuildCommand(allowPayment: true));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        AutoSaveStatus = "";
        await LoadCatalogAsync();
        await PopulateFromConsultationAsync(res.Value!.Consultation);
        SetInfo($"Consultation finalized! {res.Value.StockDeltas.Count} stock item(s) updated.");
        if (openPreview)
            await PreviewReportAsync();
    }
}
