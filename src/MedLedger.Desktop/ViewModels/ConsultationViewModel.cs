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

    [ObservableProperty] private Guid? _consultationId;
    [ObservableProperty] private Guid? _appointmentId;
    [ObservableProperty] private string _patientHeader = "Select an appointment to begin consultation";
    [ObservableProperty] private string _consultationStatus = "DRAFT";
    [ObservableProperty] private bool _isFinalized;
    [ObservableProperty] private bool _isDraft = true;
    [ObservableProperty] private string _currencyCode = "INR";
    [ObservableProperty] private string _autoSaveStatus = "";

    private CancellationTokenSource? _autoSaveCts;
    private readonly SemaphoreSlim _autoSaveGate = new(1, 1);
    private readonly List<PrescriptionLineVm> _subscribedItems = [];
    private bool _suppressAutoSave;
    private bool _hasPendingAutoSave;

    internal TimeSpan AutoSaveDebounce { get; set; } = TimeSpan.FromMilliseconds(700);
    internal bool HasPendingAutoSave => _hasPendingAutoSave;

    private static readonly HashSet<string> AutoSaveDraftProperties = new(StringComparer.Ordinal)
    {
        nameof(VitalBp), nameof(VitalTemp), nameof(VitalPulse), nameof(VitalSpo2), nameof(VitalWeight),
        nameof(ChiefComplaint), nameof(DiagnosisSummary), nameof(ClinicalNotes),
        nameof(FollowUpMode), nameof(FollowUpAmount), nameof(FollowUpDateValue),
        nameof(ConsultationFee), nameof(MedicineCharge), nameof(DiscountAmount)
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
    [ObservableProperty] private ClinicTreatmentItem? _selectedCatalogTreatment;
    public ObservableCollection<ClinicTreatmentItem> CatalogTreatments { get; } = [];
    public ObservableCollection<ClinicTreatmentItem> SelectedTreatments { get; } = [];

    // Billing fields (base ConsultationFee strictly separate from SelectedTreatments!)
    [ObservableProperty] private decimal _consultationFee;
    [ObservableProperty] private decimal _medicineCharge;
    [ObservableProperty] private decimal _discountAmount;
    [ObservableProperty] private string _paymentStatus = "UNPAID";
    [ObservableProperty] private string _paymentMode = "CASH";

    public decimal TreatmentsTotal => SelectedTreatments.Sum(t => t.Fee);
    public decimal GrandTotal => Math.Max(0m, ConsultationFee + TreatmentsTotal + MedicineCharge - DiscountAmount);
    public string TreatmentsTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{TreatmentsTotal:N2}";
    public string GrandTotalText => $"{ScaledMath.CurrencySymbol(CurrencyCode)}{GrandTotal:N2}";
    public bool HasSelectedTreatments => SelectedTreatments.Count > 0;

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

    public ObservableCollection<MedicinePickerOption> CatalogMedicines { get; } = [];
    public ObservableCollection<PrescriptionLineVm> Items { get; } = [];
    public ObservableCollection<ConsultationAddendum> Addendums { get; } = [];
    public ObservableCollection<ClinicalReport> Reports { get; } = [];
    public ObservableCollection<PatientConsultationDetailVm> PatientHistory { get; } = [];

    public event Func<Task>? BackRequested;
    public event Func<PdfPreviewRequest, Task>? PreviewRequested;
    public event Func<string, PrescriptionLineVm, bool, Task<PrescriptionLineVm?>>? MedicineEntryRequested;

    public ConsultationViewModel(IConsultationService consultations, IInventoryService inventory, IReportPdfService reports, IPatientService patients, IFileDialogService dialogs, ISettingsService settings)
    {
        _consultations = consultations;
        _inventory = inventory;
        _reports = reports;
        _patients = patients;
        _dialogs = dialogs;
        _settings = settings;

        PropertyChanged += OnDraftPropertyChanged;
        Items.CollectionChanged += OnDraftCollectionChanged;
        SelectedTreatments.CollectionChanged += OnDraftCollectionChanged;
    }

    private void OnDraftPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && AutoSaveDraftProperties.Contains(e.PropertyName))
            ScheduleAutoSave();
    }

    private void OnDraftCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, Items))
            SyncItemSubscriptions();
        ScheduleAutoSave();
    }

    private void OnPrescriptionLinePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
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
                SetError($"Draft auto-save failed: {ex.Message}");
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

    public async Task FlushPendingDraftAsync()
    {
        CancelPendingTimer();
        if (_hasPendingAutoSave && ConsultationId.HasValue && !IsFinalized)
            await SaveDraftCoreAsync(CancellationToken.None);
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
        await _autoSaveGate.WaitAsync();
        _autoSaveGate.Release();
    }

    partial void OnPaymentStatusChanged(string value) => OnPropertyChanged(nameof(IsPaymentModeEnabled));
    partial void OnConsultationFeeChanged(decimal value) => NotifyBillingTotals();
    partial void OnMedicineChargeChanged(decimal value) => NotifyBillingTotals();
    partial void OnDiscountAmountChanged(decimal value) => NotifyBillingTotals();

    private void NotifyBillingTotals()
    {
        OnPropertyChanged(nameof(TreatmentsTotal));
        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(TreatmentsTotalText));
        OnPropertyChanged(nameof(GrandTotalText));
        OnPropertyChanged(nameof(HasSelectedTreatments));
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

    public async Task OpenAppointmentAsync(Guid appointmentId)
    {
        try
        {
            await FlushPendingDraftAsync();
            AppointmentId = appointmentId;
            SelectedTabIndex = 0;
            await LoadTreatmentsCatalogAsync();
            await LoadCatalogAsync();

            var res = await _consultations.GetOrCreateDraftAsync(appointmentId);
            if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
            await PopulateFromConsultationAsync(res.Value!);
        }
        catch (Exception ex)
        {
            SetError($"Failed to open consultation: {ex.Message}");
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
                ScaledMath.FromMilliUnits(m.CurrentQuantityMilli),
                m.UnitPriceMinor.HasValue ? ScaledMath.FromMinorUnits(m.UnitPriceMinor.Value) : 0m,
                st));
        }
    }

    private async Task PopulateFromConsultationAsync(Consultation c)
    {
        _suppressAutoSave = true;
        CancelPendingTimer();
        _hasPendingAutoSave = false;
        try
        {
        ConsultationId = c.Id;
        ConsultationStatus = c.Status;
        IsFinalized = c.Status == "FINALIZED";
        IsDraft = !IsFinalized;
        AutoSaveStatus = IsDraft ? "Auto-save on" : "";
        CurrencyCode = c.CurrencyCode ?? "INR";

        var patientRes = await _patients.GetByIdAsync(c.PatientId);
        Patient? patient = null;
        if (patientRes.IsSuccess)
        {
            patient = patientRes.Value!;
            PatientHeader = $"{patient.PatientCode} — {patient.FullName} ({patient.Sex})";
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
        if (!string.IsNullOrWhiteSpace(c.TreatmentsJson))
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
        ConsultationFee = Math.Max(0m, combinedConsult - SelectedTreatments.Sum(t => t.Fee));
        if (IsDraft && combinedConsult == 0m && DefaultConsultationFee > 0m)
            ConsultationFee = DefaultConsultationFee;
        NotifyBillingTotals();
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

        Reports.Clear();
        var rpts = await _reports.GetByConsultationAsync(c.Id);
        foreach (var r in rpts) Reports.Add(r);
        }
        finally
        {
            SyncItemSubscriptions();
            _suppressAutoSave = false;
        }
    }

    private async Task LoadPatientHistoryAsync(Guid patientId, Guid currentConsultationId, Patient? patient)
    {
        PatientHistory.Clear();
        var histRes = await _patients.GetHistoryAsync(patientId);
        if (!histRes.IsSuccess) return;

        foreach (var prev in histRes.Value!)
        {
            if (prev.Id == currentConsultationId) continue;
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

            PatientHistory.Add(new PatientConsultationDetailVm(
                PatientsViewModel.FormatVisitDateWithAge(prev.FinalizedAt, patient?.DateOfBirth, patient?.IsDobEstimated ?? false),
                string.IsNullOrWhiteSpace(prev.DiagnosisSummary) ? "—" : prev.DiagnosisSummary,
                string.IsNullOrWhiteSpace(prev.ChiefComplaint) ? "—" : prev.ChiefComplaint,
                PatientsViewModel.FormatVitals(prev.VitalsJson),
                string.IsNullOrWhiteSpace(prev.ClinicalNotes) ? "—" : prev.ClinicalNotes,
                string.IsNullOrWhiteSpace(prev.FollowUpDate) ? "—" : prev.FollowUpDate,
                billing,
                prev.PaymentStatus,
                rxList,
                addList));
        }
    }

    private SaveConsultationCommand BuildCommand(bool allowPayment) => new(
        SerializeVitals(),
        string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
        string.IsNullOrWhiteSpace(DiagnosisSummary) ? null : DiagnosisSummary.Trim(),
        string.IsNullOrWhiteSpace(ClinicalNotes) ? null : ClinicalNotes.Trim(),
        ComputeFollowUpDate()?.ToString("yyyy-MM-dd"),
        ConsultationFee + TreatmentsTotal,
        MedicineCharge > 0 ? MedicineCharge : null,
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
        SerializeTreatments());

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
    public async Task FinalizeAsync()
    {
        if (!ConsultationId.HasValue || IsFinalized) return;
        await CancelAndDrainAutoSaveAsync();
        var res = await _consultations.FinalizeAsync(ConsultationId.Value, BuildCommand(allowPayment: true));
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        AutoSaveStatus = "";
        await LoadCatalogAsync();
        await PopulateFromConsultationAsync(res.Value!.Consultation);
        SetInfo($"Consultation finalized! {res.Value.StockDeltas.Count} stock item(s) updated.");
    }

    [RelayCommand]
    public async Task UpdatePaymentAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        var res = await _consultations.UpdatePaymentAsync(
            ConsultationId.Value, PaymentStatus,
            PaymentStatus == "PAID" ? PaymentMode : null,
            null, ConsultationFee + TreatmentsTotal, MedicineCharge, DiscountAmount);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        await PopulateFromConsultationAsync(res.Value!);
        SetInfo($"Payment updated to {PaymentStatus}.");
    }
}
