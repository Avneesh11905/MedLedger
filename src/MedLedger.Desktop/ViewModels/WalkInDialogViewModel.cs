using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class WalkInDialogViewModel : ViewModelBase
{
    private readonly IPatientService _patients;
    private readonly IAppointmentService _appointments;
    private readonly ISettingsService _settings;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isNewPatient = true;
    [ObservableProperty] private string _fullName = "";
    [ObservableProperty] private string _phoneE164 = "+91";
    [ObservableProperty] private string _sex = "FEMALE";
    [ObservableProperty] private string _dobOrAgeInput = "";
    [ObservableProperty] private string _allergies = "";
    [ObservableProperty] private string _chronicConditions = "";
    [ObservableProperty] private string _chiefComplaint = "";
    [ObservableProperty] private PatientOption? _selectedPatient;
    [ObservableProperty] private string _patientSearchText = "";
    [ObservableProperty] private string _visitType = "FIRST_VISIT";
    [ObservableProperty] private Guid? _followUpOfConsultationId;
    [ObservableProperty] private EpisodeRootOption? _selectedEpisodeRootOption;
    [ObservableProperty] private string? _visitTypeHint;
    [ObservableProperty] private string? _inlineError;
    private int _visitContextVersion;

    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);
    public bool IsFirstVisit => !IsFollowUp;
    public bool HasPriorVisits => EpisodeRootOptions.Count > 0;
    public bool ShowEpisodeRootPicker => IsFollowUp && EpisodeRootOptions.Count > 1;
    public bool ShowVisitTypeHint => !string.IsNullOrWhiteSpace(VisitTypeHint);

    public int SelectedTabIndex
    {
        get => IsNewPatient ? 0 : 1;
        set
        {
            var isNew = value == 0;
            if (IsNewPatient != isNew)
                IsNewPatient = isNew;
        }
    }
    public string PrimaryButtonLabel => IsNewPatient ? "Create & Start Consult" : "Start Consult";
    public string[] SexOptions { get; } = DomainConstants.ValidSexValues;
    public ObservableCollection<PatientOption> PatientOptions { get; } = [];
    public ObservableCollection<EpisodeRootOption> EpisodeRootOptions { get; } = [];

    public event Func<Guid, Task>? OpenConsultationRequested;

    public WalkInDialogViewModel(IPatientService patients, IAppointmentService appointments, ISettingsService settings)
    {
        _patients = patients;
        _appointments = appointments;
        _settings = settings;
    }

    partial void OnIsNewPatientChanged(bool value)
    {
        InlineError = null;
        OnPropertyChanged(nameof(SelectedTabIndex));
        OnPropertyChanged(nameof(PrimaryButtonLabel));
    }

    partial void OnVisitTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsFollowUp));
        OnPropertyChanged(nameof(IsFirstVisit));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));
    }

    partial void OnVisitTypeHintChanged(string? value) => OnPropertyChanged(nameof(ShowVisitTypeHint));

    partial void OnFollowUpOfConsultationIdChanged(Guid? value)
    {
        var match = EpisodeRootOptions.FirstOrDefault(x => x.ConsultationId == value);
        if (!ReferenceEquals(SelectedEpisodeRootOption, match))
            SelectedEpisodeRootOption = match;
    }

    partial void OnSelectedEpisodeRootOptionChanged(EpisodeRootOption? value)
    {
        if (value is not null && FollowUpOfConsultationId != value.ConsultationId)
            FollowUpOfConsultationId = value.ConsultationId;
    }

    partial void OnSelectedPatientChanged(PatientOption? value)
    {
        if (value is null)
        {
            EpisodeRootOptions.Clear();
            VisitType = "FIRST_VISIT";
            FollowUpOfConsultationId = null;
            VisitTypeHint = null;
            OnPropertyChanged(nameof(HasPriorVisits));
            OnPropertyChanged(nameof(ShowEpisodeRootPicker));
            return;
        }
        _ = LoadVisitContextAsync(value.Id);
    }

    [RelayCommand]
    public void SetVisitType(string mode)
    {
        var next = FollowUpRules.NormalizeVisitType(mode);
        if (next == "FOLLOW_UP" && !HasPriorVisits) return;
        VisitType = next;
        if (next == "FOLLOW_UP")
        {
            if (FollowUpOfConsultationId is null && EpisodeRootOptions.Count > 0)
                FollowUpOfConsultationId = EpisodeRootOptions[0].ConsultationId;
        }
        else
        {
            FollowUpOfConsultationId = null;
        }
        VisitTypeHint = null;
    }

    private async Task LoadVisitContextAsync(Guid patientId)
    {
        var version = ++_visitContextVersion;
        var ctx = await FollowUpVisitHelper.LoadContextAsync(_patients, _settings, patientId);
        if (version != _visitContextVersion) return;

        EpisodeRootOptions.Clear();
        foreach (var opt in ctx.RootOptions)
            EpisodeRootOptions.Add(opt);

        VisitType = ctx.SuggestedVisitType;
        FollowUpOfConsultationId = ctx.SuggestedRootId;
        VisitTypeHint = ctx.HintText;

        OnPropertyChanged(nameof(HasPriorVisits));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));
    }

    public async Task OpenAsync(bool startWithNewPatient = true)
    {
        InlineError = null;
        IsNewPatient = startWithNewPatient;
        FullName = "";
        PhoneE164 = "+91";
        Sex = "FEMALE";
        DobOrAgeInput = "";
        Allergies = "";
        ChronicConditions = "";
        ChiefComplaint = "";
        SelectedPatient = null;
        PatientSearchText = "";
        VisitType = "FIRST_VISIT";
        FollowUpOfConsultationId = null;
        VisitTypeHint = null;
        EpisodeRootOptions.Clear();
        OnPropertyChanged(nameof(HasPriorVisits));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));

        var page = await _patients.SearchAsync(null, 1, 500, false);
        PatientOptions.Clear();
        foreach (var p in page.Items.OrderBy(x => x.FullName))
            PatientOptions.Add(new PatientOption(p.Id, $"{p.PatientCode} — {p.FullName} ({p.PhoneE164})"));

        IsOpen = true;
    }

    [RelayCommand]
    public void Cancel()
    {
        InlineError = null;
        IsOpen = false;
    }

    public void NormalizeDobInput()
    {
        if (string.IsNullOrWhiteSpace(DobOrAgeInput)) return;
        if (FlexibleDateParser.TryParseDob(DobOrAgeInput, out var parsed, out _))
            DobOrAgeInput = FlexibleDateParser.FormatDisplay(parsed);
    }

    [RelayCommand]
    public async Task StartWalkInAsync()
    {
        InlineError = null;
        try
        {
            Guid patientId;
            bool duplicateWarning = false;

            if (IsNewPatient)
            {
                if (string.IsNullOrWhiteSpace(FullName)) { InlineError = "Enter patient's full name."; return; }
                if (string.IsNullOrWhiteSpace(PhoneE164) || PhoneE164.Trim() == "+91") { InlineError = "Enter patient's phone number."; return; }

                string? dob = null;
                bool isEstimated = false;
                if (!string.IsNullOrWhiteSpace(DobOrAgeInput))
                {
                    if (!FlexibleDateParser.TryParseDob(DobOrAgeInput, out var parsedDob, out isEstimated))
                    {
                        InlineError = "Enter a valid DOB (e.g., 11/9/05, 11-09-2005) or age (e.g., 32).";
                        return;
                    }
                    DobOrAgeInput = FlexibleDateParser.FormatDisplay(parsedDob);
                    dob = FlexibleDateParser.FormatIso(parsedDob);
                }

                var defaultCc = PhoneHelper.InferCountryCode(await _settings.GetAsync(SettingsKeys.ClinicPhone, ""));
                var normalizedPhone = PhoneHelper.Normalize(PhoneE164, defaultCc);
                PhoneE164 = normalizedPhone;

                var created = await _patients.CreateAsync(new PatientUpsertCommand(
                    FullName.Trim(), dob, isEstimated, Sex, null, normalizedPhone,
                    null, null, null, null, null,
                    string.IsNullOrWhiteSpace(Allergies) ? null : Allergies.Trim(),
                    string.IsNullOrWhiteSpace(ChronicConditions) ? null : ChronicConditions.Trim(),
                    null, "NONE", false));
                if (!created.IsSuccess) { InlineError = created.Error!.Message; return; }
                patientId = created.Value!.Patient.Id;
                duplicateWarning = created.Value.DuplicateWarning;
            }
            else
            {
                var opt = SelectedPatient;
                if (opt == null && !string.IsNullOrWhiteSpace(PatientSearchText))
                {
                    var term = PatientSearchText.Trim();
                    opt = PatientOptions.FirstOrDefault(x => string.Equals(x.Display, term, StringComparison.OrdinalIgnoreCase));
                    if (opt == null)
                    {
                        var matches = PatientOptions.Where(x => x.Display.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (matches.Count == 1) opt = matches[0];
                    }
                }
                if (opt == null) { InlineError = "Select an existing patient from the list."; return; }
                patientId = opt.Id;
            }

            var rawDur = await _settings.GetAsync(SettingsKeys.DefaultAppointmentDuration, DomainConstants.DefaultAppointmentDurationMinutes.ToString());
            var duration = int.TryParse(rawDur, out var d) && d > 0 ? d : DomainConstants.DefaultAppointmentDurationMinutes;

            var booked = await _appointments.BookAsync(new BookAppointmentCommand(
                patientId,
                DateTimeOffset.UtcNow,
                duration,
                string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
                null,
                IsWalkIn: true,
                AllowOverlapOverride: true,
                VisitType: IsNewPatient ? "FIRST_VISIT" : VisitType,
                FollowUpOfConsultationId: !IsNewPatient && IsFollowUp ? FollowUpOfConsultationId : null));
            if (!booked.IsSuccess) { InlineError = booked.Error!.Message; return; }

            var checkedIn = await _appointments.UpdateStatusAsync(booked.Value!.Id, "CHECKED_IN");
            if (!checkedIn.IsSuccess) { InlineError = checkedIn.Error!.Message; return; }

            IsOpen = false;
            SetInfo(duplicateWarning
                ? "Walk-in started (note: matching phone/name already exists)."
                : "Walk-in started and checked in.");

            if (OpenConsultationRequested != null)
                await OpenConsultationRequested(booked.Value.Id);
        }
        catch (Exception ex)
        {
            InlineError = MedLedger.Desktop.Helpers.FriendlyErrors.DescribeAndLog(ex, "starting the walk-in visit");
        }
    }
}
