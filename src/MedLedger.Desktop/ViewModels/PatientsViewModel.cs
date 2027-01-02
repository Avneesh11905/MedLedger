using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record PatientRow(Guid Id, string PatientCode, string FullName, string Phone, bool IsActive, string StatusLabel, bool HasUnpaid = false, string? UnpaidBadgeText = null)
{
    public string UnpaidLabel => string.IsNullOrWhiteSpace(UnpaidBadgeText) ? "Unpaid" : UnpaidBadgeText;
}

public sealed record PatientPrescriptionSummary(string MedicineName, string DosageLine, string SourceBadge, string QuantityText, string Instructions)
{
    public bool IsExternal => string.Equals(SourceBadge, "EXTERNAL", StringComparison.OrdinalIgnoreCase);
    public string SourceDisplayLabel => IsExternal ? "Buy outside" : "Given at clinic";
    public string SourceBadgeKey => IsExternal ? "EXTERNAL" : "IN_CLINIC";
    public string SourceBg => IsExternal ? ThemeManager.Pick("#EFF6FF", "#0F2540") : ThemeManager.Pick("#CCFBF1", "#134E4A");
    public string SourceFg => IsExternal ? ThemeManager.Pick("#1D4ED8", "#93C5FD") : ThemeManager.Pick("#0F766E", "#CCFBF1");
    public string DetailsLine => string.Join("  •  ", new[]
    {
        string.IsNullOrWhiteSpace(DosageLine) ? null : DosageLine,
        string.IsNullOrWhiteSpace(Instructions) || Instructions == "—" ? null : Instructions
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
}
public sealed record PatientAddendumSummary(string AuthorName, string CreatedAtLocal, string NoteText);
public sealed record PatientConsultationDetailVm(
    string VisitDateLocal,
    string Diagnosis,
    string ChiefComplaint,
    string VitalsText,
    string ClinicalNotes,
    string FollowUpDate,
    string BillingSummary,
    string PaymentStatus,
    IReadOnlyList<PatientPrescriptionSummary> Prescriptions,
    IReadOnlyList<PatientAddendumSummary> Addendums,
    Guid? AppointmentId = null,
    Guid? ConsultationId = null,
    string? TreatmentsSummary = null,
    string VisitType = "FIRST_VISIT",
    Guid? FollowUpOfConsultationId = null,
    string? EpisodeRoleLabel = null)
{
    private static bool HasValue(string? s) => !string.IsNullOrWhiteSpace(s) && s.Trim() != "—";

    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);
    public string VisitTypeLabel => !string.IsNullOrWhiteSpace(EpisodeRoleLabel) ? EpisodeRoleLabel : (IsFollowUp ? "Follow-Up" : "First Visit");
    public string VisitTypeBadgeKey => IsFollowUp ? "CONFIRMED" : "IN_CLINIC";
    public string DisplayTitle => HasValue(Diagnosis) ? Diagnosis : "General Visit";
    public bool HasChiefComplaint => HasValue(ChiefComplaint);
    public bool HasVitals => HasValue(VitalsText);
    public bool HasClinicalNotes => HasValue(ClinicalNotes);
    public bool HasFollowUp => HasValue(FollowUpDate);
    public bool HasAnyMetadata => HasChiefComplaint || HasVitals || HasClinicalNotes || HasFollowUp;
    public string FollowUpDateDisplay => DateOnly.TryParse(FollowUpDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
        ? d.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
        : FollowUpDate;
    public bool CanOpen => AppointmentId.HasValue;
    public bool CanPrintInvoice => ConsultationId.HasValue;
    public bool HasTreatments => !string.IsNullOrWhiteSpace(TreatmentsSummary);
    public bool HasPrescriptions => Prescriptions.Count > 0;
    public bool IsUnpaid => string.Equals(PaymentStatus, "UNPAID", StringComparison.OrdinalIgnoreCase);
    public string AccentColor => IsUnpaid ? ThemeManager.Pick("#D97706", "#F59E0B") : ThemeManager.Pick("#0F766E", "#2DD4BF");
    public string OpenLabel => IsUnpaid ? "Settle →" : "Open →";
}

public sealed record PatientAppointmentDetailVm(
    string DateTimeLocal,
    string Status,
    string ChiefComplaint,
    string WalkInLabel);

public partial class PatientsViewModel : ViewModelBase
{
    private readonly IPatientService _patients;
    private readonly IAppointmentService _appointments;
    private readonly ISettingsService _settings;
    private readonly IReportPdfService _reports;
    private readonly IPdfGenerator _pdfGenerator;
    private readonly IFileDialogService _dialogs;
    private readonly IAppPaths _paths;

    private CancellationTokenSource? _searchCts;
    private int _loadVersion;

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private bool _includeInactive;
    [ObservableProperty] private bool _onlyUnpaid;
    [ObservableProperty] private string _sortMode = "Name A–Z";
    public string[] SortOptions { get; } = ["Name A–Z", "Added Order"];
    [ObservableProperty] private PatientRow? _selectedPatient;

    public event Func<Guid, int, Task>? OpenConsultationRequested;
    public event Func<Guid, Task>? BookAppointmentRequested;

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

    partial void OnOnlyUnpaidChanged(bool value) => _ = LoadAsync();
    partial void OnIncludeInactiveChanged(bool value) => _ = LoadAsync();
    [ObservableProperty] private Patient? _selectedPatientDetail;
    public string SelectedPatientAgeText
        => FormatAgeAtDate(SelectedPatientDetail?.DateOfBirth, SelectedPatientDetail?.IsDobEstimated ?? false, DateOnly.FromDateTime(DateTime.Today)) ?? "Age —";
    public string SelectedPatientInitials
    {
        get
        {
            var parts = (SelectedPatientDetail?.FullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }
    }
    partial void OnSelectedPatientDetailChanged(Patient? value)
    {
        OnPropertyChanged(nameof(SelectedPatientAgeText));
        OnPropertyChanged(nameof(SelectedPatientInitials));
    }
    [ObservableProperty] private bool _hasSelectedPatient;
    [ObservableProperty] private bool _isEditorOpen;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private Guid? _editingPatientId;

    [ObservableProperty] private int _totalPatients;
    [ObservableProperty] private int _activeCount;
    [ObservableProperty] private int _unpaidCount;
    [ObservableProperty] private int _archivedCount;
    public bool HasAnyUnpaid => UnpaidCount > 0;
    public string UnpaidSummaryColor => HasAnyUnpaid ? ThemeManager.Pick("#9A3412", "#FDBA74") : ThemeManager.Pick("#64748B", "#8CA1A4");
    public string CountSummary => TotalPatients == 1 ? "1 patient" : $"{TotalPatients} patients";
    public bool HasPatients => Patients.Count > 0;
    public bool IsEmptyStateVisible => !IsEditorOpen && !HasSelectedPatient;
    public string ArchiveActionLabel => SelectedPatient?.IsActive == false ? "Restore" : "Archive";
    partial void OnHasSelectedPatientChanged(bool value) => OnPropertyChanged(nameof(IsEmptyStateVisible));
    partial void OnSortModeChanged(string value) => _ = LoadAsync();
    partial void OnIsEditorOpenChanged(bool value) => OnPropertyChanged(nameof(IsEmptyStateVisible));
    partial void OnUnpaidCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasAnyUnpaid));
        OnPropertyChanged(nameof(UnpaidSummaryColor));
    }
    partial void OnTotalPatientsChanged(int value) => OnPropertyChanged(nameof(CountSummary));

    // Editor fields
    [ObservableProperty] private string _fullName = "";
    [ObservableProperty] private string _dateOfBirthInput = "";
    [ObservableProperty] private bool _isDobEstimated;
    [ObservableProperty] private string _sex = "FEMALE";
    [ObservableProperty] private string _bloodGroup = "";
    [ObservableProperty] private string _phoneE164 = "+91";
    [ObservableProperty] private string _alternatePhone = "";
    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _allergies = "";
    [ObservableProperty] private string _chronicConditions = "";
    [ObservableProperty] private string _medicalNotes = "";
    [ObservableProperty] private string _preferredChannel = "WHATSAPP";
    [ObservableProperty] private bool _emailOptIn;

    public string[] SexOptions { get; } = DomainConstants.ValidSexValues;
    public string[] ChannelOptions { get; } = DomainConstants.ValidPreferredChannels;
    public string[] BloodGroupOptions { get; } = ["", "A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"];

    public ObservableCollection<PatientRow> Patients { get; } = [];
    public ObservableCollection<PatientConsultationDetailVm> SelectedHistory { get; } = [];
    public ObservableCollection<PatientAppointmentDetailVm> SelectedAppointments { get; } = [];

    public PatientsViewModel(IPatientService patients, IAppointmentService appointments, ISettingsService settings, IReportPdfService reports, IPdfGenerator pdfGenerator, IFileDialogService dialogs, IAppPaths paths)
    {
        _patients = patients;
        _appointments = appointments;
        _settings = settings;
        _reports = reports;
        _pdfGenerator = pdfGenerator;
        _dialogs = dialogs;
        _paths = paths;
    }

    [RelayCommand]
    public async Task BookAppointmentForSelectedAsync()
    {
        if (SelectedPatient == null) return;
        if (BookAppointmentRequested != null)
            await BookAppointmentRequested(SelectedPatient.Id);
    }

    public Task RefreshSelectedDetailsAsync()
        => SelectedPatient is null ? Task.CompletedTask : LoadDetailsAsync(SelectedPatient.Id);

    [RelayCommand]
    public async Task LoadAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        try
        {
            var prevId = SelectedPatient?.Id;
            var page = await _patients.SearchAsync(SearchQuery, 1, 200, IncludeInactive);
            var unpaidBalances = await _patients.GetUnpaidBalancesByPatientAsync();
            if (version != _loadVersion)
                return;

            var orderedPatients = SortMode == "Added Order"
                ? page.Items.OrderBy(p => p.CreatedAt).ThenBy(p => p.FullName, StringComparer.OrdinalIgnoreCase).ToList()
                : page.Items.OrderBy(p => p.FullName, StringComparer.OrdinalIgnoreCase).ToList();

            Patients.Clear();
            var active = 0;
            var unpaid = 0;
            var archived = 0;
            foreach (var p in orderedPatients)
            {
                var hasUnpaid = unpaidBalances.TryGetValue(p.Id, out var bal);
                var unpaidBadge = hasUnpaid ? $"{ScaledMath.FormatMoney(bal.AmountMinor, bal.CurrencyCode)} due" : null;
                if (OnlyUnpaid && !hasUnpaid) continue;
                if (p.IsActive) active++;
                else archived++;
                if (hasUnpaid) unpaid++;
                Patients.Add(new PatientRow(
                    p.Id, p.PatientCode, p.FullName, p.PhoneE164,
                    p.IsActive, p.IsActive ? "Active" : "Archived", hasUnpaid, unpaidBadge));
            }

            TotalPatients = Patients.Count;
            ActiveCount = active;
            UnpaidCount = unpaid;
            ArchivedCount = archived;
            OnPropertyChanged(nameof(HasPatients));

            if (prevId.HasValue)
                SelectedPatient = Patients.FirstOrDefault(x => x.Id == prevId.Value);
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading patients"));
        }
    }

    partial void OnSelectedPatientChanged(PatientRow? value)
    {
        HasSelectedPatient = value != null;
        OnPropertyChanged(nameof(ArchiveActionLabel));
        if (value != null)
        {
            IsEditorOpen = false;
            _ = LoadDetailsAsync(value.Id);
        }
        else
        {
            SelectedPatientDetail = null;
            SelectedHistory.Clear();
            SelectedAppointments.Clear();
        }
    }

    private async Task LoadDetailsAsync(Guid patientId)
    {
        SelectedHistory.Clear();
        SelectedAppointments.Clear();

        var detailRes = await _patients.GetByIdAsync(patientId);
        SelectedPatientDetail = detailRes.IsSuccess ? detailRes.Value : null;

        var histRes = await _patients.GetHistoryAsync(patientId);
        if (histRes.IsSuccess)
        {
            foreach (var c in histRes.Value!)
            {
                var dateLocal = FormatVisitDateWithAge(c.FinalizedAt, SelectedPatientDetail?.DateOfBirth, SelectedPatientDetail?.IsDobEstimated ?? false);

                var cur = c.CurrencyCode ?? "INR";
                var netMinor = (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0) - c.DiscountAmountMinor;
                var billing = $"{ScaledMath.FormatMoney(netMinor, cur)} ({c.PaymentStatus}{(string.IsNullOrWhiteSpace(c.PaymentMode) ? "" : " • " + c.PaymentMode)})";

                var rxList = c.PrescriptionItems.Select(i => new PatientPrescriptionSummary(
                    i.MedicineNameSnapshot,
                    string.Join(" • ", new[] { i.Dosage, i.Frequency, i.Route, i.Duration }.Where(s => !string.IsNullOrWhiteSpace(s))),
                    i.DispensingSource == "EXTERNAL_PHARMACY" ? "EXTERNAL" : "IN CLINIC",
                    ScaledMath.FormatQuantity(i.QuantityPrescribedMilli, i.UnitSnapshot),
                    string.IsNullOrWhiteSpace(i.Instructions) ? "—" : i.Instructions)).ToList();

                var addList = c.Addendums.OrderBy(a => a.CreatedAt).Select(a => new PatientAddendumSummary(
                    a.AuthorName,
                    TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy, hh:mm tt"),
                    a.NoteText)).ToList();

                SelectedHistory.Add(new PatientConsultationDetailVm(
                    dateLocal,
                    string.IsNullOrWhiteSpace(c.DiagnosisSummary) ? "—" : c.DiagnosisSummary,
                    string.IsNullOrWhiteSpace(c.ChiefComplaint) ? "—" : c.ChiefComplaint,
                    FormatVitals(c.VitalsJson),
                    string.IsNullOrWhiteSpace(c.ClinicalNotes) ? "—" : c.ClinicalNotes,
                    string.IsNullOrWhiteSpace(c.FollowUpDate) ? "—" : c.FollowUpDate,
                    billing,
                    c.PaymentStatus,
                    rxList,
                    addList,
                    c.AppointmentId,
                    c.Id,
                    FormatTreatmentsSummary(c, cur),
                    c.VisitType,
                    c.FollowUpOfConsultationId));
            }
        }

        var appts = await _appointments.GetByPatientAsync(patientId);
        foreach (var a in appts)
        {
            var startLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledStartUtc), TimeZoneInfo.Local);
            var endLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledEndUtc), TimeZoneInfo.Local);
            var ageText = FormatAgeAtDate(SelectedPatientDetail?.DateOfBirth, SelectedPatientDetail?.IsDobEstimated ?? false, DateOnly.FromDateTime(startLocal.DateTime));
            var walkInLabel = ageText is not null
                ? $"{(a.IsWalkIn ? "Walk-in" : "Scheduled")} • {ageText}"
                : (a.IsWalkIn ? "Walk-in" : "Scheduled");
            SelectedAppointments.Add(new PatientAppointmentDetailVm(
                $"{startLocal:dd MMM yyyy, hh:mm tt} – {endLocal:hh:mm tt}",
                a.Status,
                string.IsNullOrWhiteSpace(a.ChiefComplaint) ? "—" : a.ChiefComplaint,
                walkInLabel));
        }
    }

    internal static string? FormatTreatmentsSummary(Consultation c, string cur)
    {
        if (c.Treatments.Count > 0)
        {
            return string.Join(", ", c.Treatments
                .OrderBy(t => t.CreatedAt)
                .Select(t => $"{t.NameSnapshot} ({ScaledMath.FormatMoney(t.FeeSnapshotMinor, cur)})"));
        }

        if (!string.IsNullOrWhiteSpace(c.TreatmentsJson))
        {
            try
            {
                var legacy = System.Text.Json.JsonSerializer.Deserialize<List<ClinicTreatmentItem>>(c.TreatmentsJson);
                if (legacy is { Count: > 0 })
                    return string.Join(", ", legacy.Select(t => $"{t.Name} ({ScaledMath.FormatMoney(ScaledMath.ToMinorUnits(t.Fee), cur)})"));
            }
            catch { }
        }

        return null;
    }

    internal static string FormatVisitDateWithAge(string? finalizedAtUtc, string? dobIso, bool isDobEstimated)
    {
        if (string.IsNullOrWhiteSpace(finalizedAtUtc)) return "—";
        var visitLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(finalizedAtUtc), TimeZoneInfo.Local);
        var formatted = visitLocal.ToString("dd MMM yyyy, hh:mm tt");
        var ageText = FormatAgeAtDate(dobIso, isDobEstimated, DateOnly.FromDateTime(visitLocal.DateTime));
        return ageText is not null ? $"{formatted} • {ageText}" : formatted;
    }

    internal static string? FormatAgeAtDate(string? dobIso, bool isDobEstimated, DateOnly atDate)
    {
        if (string.IsNullOrWhiteSpace(dobIso) || !DateOnly.TryParse(dobIso, out var dob) || dob > atDate)
            return null;
        var age = atDate.Year - dob.Year;
        if (atDate < dob.AddYears(age)) age--;
        return $"Age {(isDobEstimated ? "~" : "")}{age}";
    }

    internal static string FormatVitals(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
            if (dict == null || dict.Count == 0) return raw;
            var parts = new List<string>();
            if (dict.TryGetValue("bp", out var bp)) parts.Add($"BP {bp}");
            if (dict.TryGetValue("temp", out var temp))
            {
                var unit = string.Equals(dict.GetValueOrDefault("tempUnit", "F"), "C", StringComparison.OrdinalIgnoreCase) ? "°C" : "°F";
                parts.Add($"Temp {temp}{unit}");
            }
            if (dict.TryGetValue("pulse", out var pulse)) parts.Add($"Pulse {pulse} bpm");
            if (dict.TryGetValue("spo2", out var spo2)) parts.Add($"SpO2 {spo2}%");
            if (dict.TryGetValue("weight", out var wt)) parts.Add($"Wt {wt} kg");
            return parts.Count > 0 ? string.Join(" | ", parts) : raw;
        }
        catch
        {
            return raw;
        }
    }

    [RelayCommand]
    public void StartNewPatient()
    {
        SelectedPatient = null;
        IsEditing = false;
        EditingPatientId = null;
        FullName = "";
        DateOfBirthInput = "";
        IsDobEstimated = false;
        Sex = "FEMALE";
        BloodGroup = "";
        PhoneE164 = "+91";
        AlternatePhone = "";
        Email = "";
        Address = "";
        Allergies = "";
        ChronicConditions = "";
        MedicalNotes = "";
        PreferredChannel = "WHATSAPP";
        EmailOptIn = false;
        IsEditorOpen = true;
    }

    [RelayCommand]
    public async Task StartEditPatientAsync()
    {
        if (SelectedPatient == null) return;
        var res = await _patients.GetByIdAsync(SelectedPatient.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        var p = res.Value!;

        IsEditing = true;
        EditingPatientId = p.Id;
        FullName = p.FullName;
        DateOfBirthInput = DateOnly.TryParse(p.DateOfBirth, out var dob) ? FlexibleDateParser.FormatDisplay(dob) : (p.DateOfBirth ?? "");
        IsDobEstimated = p.IsDobEstimated;
        Sex = p.Sex;
        BloodGroup = p.BloodGroup ?? "";
        PhoneE164 = p.PhoneE164;
        AlternatePhone = p.AlternatePhone ?? "";
        Email = p.Email ?? "";
        Address = p.Address ?? "";
        Allergies = p.Allergies ?? "";
        ChronicConditions = p.ChronicConditions ?? "";
        MedicalNotes = p.MedicalNotes ?? "";
        PreferredChannel = p.PreferredChannel;
        EmailOptIn = p.EmailOptIn;
        IsEditorOpen = true;
    }

    [RelayCommand]
    public void CancelEditor() => IsEditorOpen = false;

    public void NormalizeDobInput()
    {
        if (string.IsNullOrWhiteSpace(DateOfBirthInput)) return;
        if (FlexibleDateParser.TryParseDob(DateOfBirthInput, out var parsed, out var estimated))
        {
            DateOfBirthInput = FlexibleDateParser.FormatDisplay(parsed);
            if (estimated) IsDobEstimated = true;
        }
    }

    [RelayCommand]
    public async Task SavePatientAsync()
    {
        string? dobIso = null;
        var isEstimated = IsDobEstimated;
        if (!string.IsNullOrWhiteSpace(DateOfBirthInput))
        {
            if (!FlexibleDateParser.TryParseDob(DateOfBirthInput, out var parsedDob, out var estFromInput))
            {
                SetError("Invalid Date of Birth. Try e.g. 11/9/05, 11-09-2005, 2005-09-11, or just an age like 21.");
                return;
            }
            DateOfBirthInput = FlexibleDateParser.FormatDisplay(parsedDob);
            dobIso = FlexibleDateParser.FormatIso(parsedDob);
            if (estFromInput) isEstimated = IsDobEstimated = true;
        }

        var defaultCc = PhoneHelper.InferCountryCode(await _settings.GetAsync(SettingsKeys.ClinicPhone, ""));
        var normalizedPhone = PhoneHelper.Normalize(PhoneE164, defaultCc);
        var normalizedAlt = string.IsNullOrWhiteSpace(AlternatePhone) ? null : PhoneHelper.Normalize(AlternatePhone, defaultCc);
        PhoneE164 = normalizedPhone;
        if (normalizedAlt is not null) AlternatePhone = normalizedAlt;

        var cmd = new PatientUpsertCommand(
            FullName,
            dobIso,
            isEstimated,
            Sex,
            string.IsNullOrWhiteSpace(BloodGroup) ? null : BloodGroup.Trim(),
            normalizedPhone,
            normalizedAlt,
            string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
            string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
            IsEditing ? SelectedPatientDetail?.EmergencyContactName : null,
            IsEditing ? SelectedPatientDetail?.EmergencyContactPhone : null,
            string.IsNullOrWhiteSpace(Allergies) ? null : Allergies.Trim(),
            string.IsNullOrWhiteSpace(ChronicConditions) ? null : ChronicConditions.Trim(),
            string.IsNullOrWhiteSpace(MedicalNotes) ? null : MedicalNotes.Trim(),
            PreferredChannel,
            EmailOptIn);

        if (IsEditing && EditingPatientId.HasValue)
        {
            var res = await _patients.UpdateAsync(EditingPatientId.Value, cmd);
            if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
            SetInfo($"Updated patient {res.Value!.PatientCode}.");
        }
        else
        {
            var res = await _patients.CreateAsync(cmd);
            if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
            var msg = $"Created patient {res.Value!.Patient.PatientCode}.";
            if (res.Value.DuplicateWarning) msg += $" Note: {res.Value.WarningMessage}";
            SetInfo(msg);
        }

        IsEditorOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task PrintFullHistoryPdfAsync()
    {
        if (SelectedPatientDetail == null) return;
        var p = SelectedPatientDetail;

        var suggested = $"{p.PatientCode}_Complete_History.pdf";
        var dest = await _dialogs.PickSaveFileAsync("Save Complete Patient History PDF", suggested, "pdf", "PDF Files", "*.pdf");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var cfg = await _settings.GetAllAsync();
        string? GetOpt(string key) => cfg.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : null;

        var histRes = await _patients.GetHistoryAsync(p.Id);
        var visits = new List<HistoryVisitPdfSection>();
        if (histRes.IsSuccess)
        {
            foreach (var c in histRes.Value!)
            {
                var dateLocal = FormatVisitDateWithAge(c.FinalizedAt, p.DateOfBirth, p.IsDobEstimated);

                var cur = c.CurrencyCode ?? "INR";
                var netMinor = (c.ConsultationFeeMinor ?? 0) + (c.MedicineChargeMinor ?? 0) - c.DiscountAmountMinor;
                var billing = $"{ScaledMath.FormatMoney(netMinor, cur)} ({c.PaymentStatus}{(string.IsNullOrWhiteSpace(c.PaymentMode) ? "" : " • " + c.PaymentMode)})";
                var treatmentsSummary = FormatTreatmentsSummary(c, cur);

                var inClinic = c.PrescriptionItems
                    .Where(i => i.DispensingSource == "IN_CLINIC" && i.QuantityDispensedMilli > 0)
                    .Select(i => new PdfPrescriptionLine(
                        i.MedicineNameSnapshot, i.Dosage ?? "—", i.Route ?? "—", i.Frequency ?? "—", i.Duration ?? "—",
                        ScaledMath.FormatQuantity(i.QuantityDispensedMilli, i.UnitSnapshot), i.Instructions ?? "—"))
                    .ToList();

                var external = c.PrescriptionItems
                    .Where(i => i.DispensingSource == "EXTERNAL_PHARMACY")
                    .Select(i => new PdfPrescriptionLine(
                        i.MedicineNameSnapshot, i.Dosage ?? "—", i.Route ?? "—", i.Frequency ?? "—", i.Duration ?? "—",
                        ScaledMath.FormatQuantity(i.QuantityPrescribedMilli, i.UnitSnapshot), i.Instructions ?? "—"))
                    .ToList();

                var addendums = c.Addendums.OrderBy(a => a.CreatedAt)
                    .Select(a => new PdfAddendumLine(
                        a.AuthorName,
                        TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.CreatedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy HH:mm"),
                        a.NoteText))
                    .ToList();

                visits.Add(new HistoryVisitPdfSection(
                    dateLocal,
                    string.IsNullOrWhiteSpace(c.DiagnosisSummary) ? "—" : c.DiagnosisSummary,
                    string.IsNullOrWhiteSpace(c.ChiefComplaint) ? "—" : c.ChiefComplaint,
                    FormatVitals(c.VitalsJson),
                    string.IsNullOrWhiteSpace(c.ClinicalNotes) ? "—" : c.ClinicalNotes,
                    string.IsNullOrWhiteSpace(c.FollowUpDate) ? "—" : c.FollowUpDate,
                    billing,
                    inClinic,
                    external,
                    addendums,
                    treatmentsSummary));
            }
        }

        var logoAbs = _paths.ResolveExistingPath(GetOpt(SettingsKeys.ClinicLogoPath));

        var model = new PatientHistoryPdfModel(
            cfg.GetValueOrDefault(SettingsKeys.ClinicName, "MedLedger Clinic"),
            GetOpt(SettingsKeys.ClinicAddress),
            GetOpt(SettingsKeys.ClinicPhone),
            GetOpt(SettingsKeys.ClinicRegNo),
            cfg.GetValueOrDefault(SettingsKeys.DoctorName, "Doctor"),
            GetOpt(SettingsKeys.DoctorQualification),
            p.PatientCode,
            p.FullName,
            $"Sex: {p.Sex}   |   Blood Group: {(string.IsNullOrWhiteSpace(p.BloodGroup) ? "—" : p.BloodGroup)}   |   DOB: {(string.IsNullOrWhiteSpace(p.DateOfBirth) ? "—" : p.DateOfBirth)}",
            string.IsNullOrWhiteSpace(p.AlternatePhone) ? p.PhoneE164 : $"{p.PhoneE164} / {p.AlternatePhone}",
            string.IsNullOrWhiteSpace(p.Address) ? "—" : p.Address,
            string.IsNullOrWhiteSpace(p.EmergencyContactName) && string.IsNullOrWhiteSpace(p.EmergencyContactPhone) ? "" : $"{p.EmergencyContactName} {p.EmergencyContactPhone}".Trim(),
            string.IsNullOrWhiteSpace(p.Allergies) ? "None recorded" : p.Allergies,
            string.IsNullOrWhiteSpace(p.ChronicConditions) ? "None recorded" : p.ChronicConditions,
            p.MedicalNotes ?? "",
            visits,
            DateTime.Now.ToString("dd MMM yyyy HH:mm"),
            logoAbs);

        var bytes = _pdfGenerator.GeneratePatientHistoryPdf(model);
        await File.WriteAllBytesAsync(dest, bytes);
        SetInfo($"Saved complete history PDF to {dest}");
        DesktopShell.OpenUrlOrFile(dest);
    }

    [RelayCommand]
    public async Task PrintInvoiceAsync(PatientConsultationDetailVm visit)
    {
        if (!visit.ConsultationId.HasValue) return;
        var res = await _reports.GenerateInvoicePdfAsync(visit.ConsultationId.Value, "A4");
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        DesktopShell.OpenUrlOrFile(res.Value!);
        SetInfo($"Invoice created: {Path.GetFileName(res.Value!)}.");
    }

    [RelayCommand]
    public async Task OpenConsultationAsync(PatientConsultationDetailVm visit)
    {
        if (visit.AppointmentId.HasValue && OpenConsultationRequested != null)
            await OpenConsultationRequested(visit.AppointmentId.Value, visit.IsUnpaid ? 3 : 0);
    }

    [RelayCommand]
    public async Task ToggleArchiveAsync()
    {
        if (SelectedPatient == null) return;
        var res = await _patients.SetActiveAsync(SelectedPatient.Id, !SelectedPatient.IsActive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo(SelectedPatient.IsActive ? "Patient archived." : "Patient restored.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task DeletePatientAsync()
    {
        if (SelectedPatient == null) return;
        var p = SelectedPatient;
        var ok = await ConfirmAsync(
            "Delete Patient?",
            $"Permanently delete '{p.FullName}' ({p.PatientCode})? Only patients without finalized consultation history can be deleted. Unvisited/draft appointments will also be removed.",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _patients.DeleteAsync(p.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SelectedPatient = null;
        SetInfo($"Deleted patient '{p.FullName}'.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task ExportPatientsCsvAsync()
    {
        var suggested = $"MedLedger_Patients_{DateTime.Now:yyyyMMdd}.xlsx";
        var dest = await _dialogs.PickSaveFileAsync("Export Patients to Excel", suggested, "xlsx", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _patients.ExportPatientsCsvAsync(dest, includeInactive: IncludeInactive);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Exported {res.Value} patient(s) to {Path.GetFileName(dest)}.");
        DesktopShell.OpenUrlOrFile(dest);
    }

    [RelayCommand]
    public async Task ImportPatientsCsvAsync()
    {
        var src = await _dialogs.PickOpenFileAsync("Import Patients from Excel", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(src)) return;

        var res = await _patients.ImportPatientsCsvAsync(src);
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
        => SampleCsvPreviewHandler?.Invoke(SampleCsvHelper.PatientsPreview);
}
