using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public partial class BookAppointmentDialogViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointments;
    private readonly IPatientService _patients;
    private readonly ISettingsService _settings;
    private Guid? _reschedulingId;
    private bool _editingIsCheckedIn;
    private bool _suppressPatientContextLoad;
    private int _visitContextVersion;
    private DateTimeOffset _originalStartUtc;
    private int _originalDurationMinutes;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isRescheduling;
    [ObservableProperty] private PatientOption? _selectedPatientOption;
    [ObservableProperty] private string _patientSearchText = "";
    [ObservableProperty] private DateTime? _bookingDate = DateTime.Today;
    [ObservableProperty] private TimeSpan? _startTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
    [ObservableProperty] private int _durationMinutes = 15;
    [ObservableProperty] private string _chiefComplaint = "";
    [ObservableProperty] private string _internalNotes = "";
    [ObservableProperty] private bool _allowOverlapOverride;
    [ObservableProperty] private string _visitType = "FIRST_VISIT";
    [ObservableProperty] private Guid? _followUpOfConsultationId;
    [ObservableProperty] private EpisodeRootOption? _selectedEpisodeRootOption;
    [ObservableProperty] private string? _visitTypeHint;
    [ObservableProperty] private string? _inlineError;

    public ObservableCollection<PatientOption> PatientOptions { get; } = [];
    public ObservableCollection<EpisodeRootOption> EpisodeRootOptions { get; } = [];

    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);
    public bool IsFirstVisit => !IsFollowUp;
    public bool HasPriorVisits => EpisodeRootOptions.Count > 0;
    public bool ShowEpisodeRootPicker => IsFollowUp && EpisodeRootOptions.Count > 1;
    public bool ShowVisitTypeHint => !string.IsNullOrWhiteSpace(VisitTypeHint);

    public bool IsBookingNew => !IsRescheduling;
    public bool CanEditTimeSlot => IsBookingNew || !_editingIsCheckedIn;
    public string DialogTitle => IsRescheduling ? "Edit Appointment" : "Book Appointment";
    public string DialogSubtitle => IsRescheduling
        ? (_editingIsCheckedIn
            ? "Update the reason for visit or internal notes. Time slot is locked after check-in."
            : "Update the date, time, duration, reason for visit, or internal notes.")
        : "Choose a patient, date, and time slot to schedule an appointment.";
    public string SaveButtonLabel => IsRescheduling ? "Save Changes" : "Save Booking";

    public event Func<DateTime, Task>? Saved;

    public BookAppointmentDialogViewModel(IAppointmentService appointments, IPatientService patients, ISettingsService settings)
    {
        _appointments = appointments;
        _patients = patients;
        _settings = settings;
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

    partial void OnSelectedPatientOptionChanged(PatientOption? value)
    {
        if (_suppressPatientContextLoad) return;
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
        _ = LoadVisitContextAsync(value.Id, preserveExisting: false);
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

    private async Task LoadVisitContextAsync(Guid patientId, bool preserveExisting)
    {
        var version = ++_visitContextVersion;
        var ctx = await FollowUpVisitHelper.LoadContextAsync(_patients, _settings, patientId);
        if (version != _visitContextVersion) return;

        EpisodeRootOptions.Clear();
        foreach (var opt in ctx.RootOptions)
            EpisodeRootOptions.Add(opt);

        if (preserveExisting)
        {
            if (IsFollowUp && FollowUpOfConsultationId is null && EpisodeRootOptions.Count > 0)
                FollowUpOfConsultationId = EpisodeRootOptions[0].ConsultationId;
            else
                SelectedEpisodeRootOption = EpisodeRootOptions.FirstOrDefault(x => x.ConsultationId == FollowUpOfConsultationId);
            VisitTypeHint = null;
        }
        else
        {
            VisitType = ctx.SuggestedVisitType;
            FollowUpOfConsultationId = ctx.SuggestedRootId;
            VisitTypeHint = ctx.HintText;
        }

        OnPropertyChanged(nameof(HasPriorVisits));
        OnPropertyChanged(nameof(ShowEpisodeRootPicker));
    }

    partial void OnIsReschedulingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBookingNew));
        OnPropertyChanged(nameof(CanEditTimeSlot));
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(DialogSubtitle));
        OnPropertyChanged(nameof(SaveButtonLabel));
    }

    public async Task OpenForNewAsync(DateTime? defaultDate = null)
    {
        await LoadPatientsAsync();
        IsRescheduling = false;
        _editingIsCheckedIn = false;
        _reschedulingId = null;
        BookingDate = defaultDate ?? DateTime.Today;
        _suppressPatientContextLoad = true;
        SelectedPatientOption = PatientOptions.FirstOrDefault();
        PatientSearchText = SelectedPatientOption?.Display ?? "";
        _suppressPatientContextLoad = false;
        StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
        DurationMinutes = 15;
        ChiefComplaint = "";
        InternalNotes = "";
        AllowOverlapOverride = false;
        VisitType = "FIRST_VISIT";
        FollowUpOfConsultationId = null;
        VisitTypeHint = null;
        InlineError = null;
        if (SelectedPatientOption is not null)
            await LoadVisitContextAsync(SelectedPatientOption.Id, preserveExisting: false);
        else
        {
            EpisodeRootOptions.Clear();
            OnPropertyChanged(nameof(HasPriorVisits));
            OnPropertyChanged(nameof(ShowEpisodeRootPicker));
        }
        OnPropertyChanged(nameof(CanEditTimeSlot));
        IsOpen = true;
    }

    public async Task OpenForPatientAsync(Guid patientId, DateTime? defaultDate = null)
    {
        await LoadPatientsAsync();
        IsRescheduling = false;
        _editingIsCheckedIn = false;
        _reschedulingId = null;
        BookingDate = defaultDate ?? DateTime.Today;
        var match = PatientOptions.FirstOrDefault(x => x.Id == patientId);
        _suppressPatientContextLoad = true;
        SelectedPatientOption = match;
        PatientSearchText = match?.Display ?? "";
        _suppressPatientContextLoad = false;
        StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
        DurationMinutes = 15;
        ChiefComplaint = "";
        InternalNotes = "";
        AllowOverlapOverride = false;
        VisitType = "FIRST_VISIT";
        FollowUpOfConsultationId = null;
        VisitTypeHint = null;
        InlineError = null;
        if (match is not null)
            await LoadVisitContextAsync(match.Id, preserveExisting: false);
        else
        {
            EpisodeRootOptions.Clear();
            OnPropertyChanged(nameof(HasPriorVisits));
            OnPropertyChanged(nameof(ShowEpisodeRootPicker));
        }
        OnPropertyChanged(nameof(CanEditTimeSlot));
        IsOpen = true;
    }

    public async Task OpenForRescheduleAsync(AppointmentRow row, DateTime currentDate)
    {
        await LoadPatientsAsync();
        _editingIsCheckedIn = row.Status == "CHECKED_IN";
        IsRescheduling = true;
        _reschedulingId = row.Id;
        BookingDate = currentDate;
        var match = PatientOptions.FirstOrDefault(x => x.Id == row.PatientId);
        _suppressPatientContextLoad = true;
        SelectedPatientOption = match;
        PatientSearchText = match?.Display ?? row.PatientName;
        _suppressPatientContextLoad = false;
        ChiefComplaint = row.ChiefComplaint == "—" ? "" : row.ChiefComplaint;
        InternalNotes = row.InternalNotes ?? "";
        AllowOverlapOverride = false;
        VisitType = FollowUpRules.NormalizeVisitType(row.VisitType);
        FollowUpOfConsultationId = VisitType == "FOLLOW_UP" ? row.FollowUpOfConsultationId : null;
        VisitTypeHint = null;
        InlineError = null;
        await LoadVisitContextAsync(row.PatientId, preserveExisting: true);

        var parts = row.TimeRange.Split('–');
        if (parts.Length == 2
            && TimeSpan.TryParse(parts[0], out var start)
            && TimeSpan.TryParse(parts[1], out var end))
        {
            StartTime = start;
            var mins = (int)Math.Round((end - start).TotalMinutes);
            DurationMinutes = mins >= 5 ? mins : 15;
        }
        else
        {
            StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
            DurationMinutes = 15;
        }

        var localStart = DateTime.SpecifyKind(
            DateOnly.FromDateTime(currentDate).ToDateTime(TimeOnly.FromTimeSpan(StartTime.Value)),
            DateTimeKind.Unspecified);
        _originalStartUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, TimeZoneInfo.Local), TimeSpan.Zero);
        _originalDurationMinutes = DurationMinutes;

        OnPropertyChanged(nameof(CanEditTimeSlot));
        OnPropertyChanged(nameof(DialogSubtitle));
        IsOpen = true;
    }

    private async Task LoadPatientsAsync()
    {
        var page = await _patients.SearchAsync(null, 1, 500, false);
        PatientOptions.Clear();
        foreach (var p in page.Items.OrderBy(x => x.FullName))
            PatientOptions.Add(new PatientOption(p.Id, $"{p.PatientCode} — {p.FullName}"));
    }

    private PatientOption? ResolvePatient()
    {
        if (SelectedPatientOption != null) return SelectedPatientOption;
        var term = PatientSearchText.Trim();
        if (string.IsNullOrEmpty(term)) return null;
        return PatientOptions.FirstOrDefault(x => string.Equals(x.Display, term, StringComparison.OrdinalIgnoreCase))
            ?? PatientOptions.Where(x => x.Display.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(2).ToList() switch
            {
                [var single] => single,
                _ => null
            };
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        InlineError = null;
        if (!BookingDate.HasValue) { InlineError = "Pick an appointment date."; return; }
        if (!StartTime.HasValue) { InlineError = "Pick a valid appointment time."; return; }

        var localDate = DateOnly.FromDateTime(BookingDate.Value);
        var time = TimeOnly.FromTimeSpan(StartTime.Value);
        var localDt = DateTime.SpecifyKind(localDate.ToDateTime(time), DateTimeKind.Unspecified);
        var utcStart = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localDt, TimeZoneInfo.Local), TimeSpan.Zero);
        var duration = DurationMinutes <= 0 ? 15 : DurationMinutes;

        if (IsRescheduling && _reschedulingId.HasValue)
        {
            var effectiveStart = _editingIsCheckedIn ? _originalStartUtc : utcStart;
            var effectiveDuration = _editingIsCheckedIn ? _originalDurationMinutes : duration;
            var timeChanged = !_editingIsCheckedIn
                && (utcStart != _originalStartUtc || duration != _originalDurationMinutes);

            var rRes = await _appointments.UpdateAsync(_reschedulingId.Value, new UpdateAppointmentCommand(
                effectiveStart,
                effectiveDuration,
                string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
                string.IsNullOrWhiteSpace(InternalNotes) ? null : InternalNotes.Trim(),
                AllowOverlapOverride,
                VisitType,
                IsFollowUp ? FollowUpOfConsultationId : null));
            if (!rRes.IsSuccess) { InlineError = rRes.Error!.Message; return; }
            IsOpen = false;
            SetInfo(timeChanged
                ? $"Appointment updated to {localDate:dd MMM yyyy} at {time:hh\\:mm tt}."
                : "Appointment details updated.");
            if (Saved != null) await Saved(BookingDate.Value);
            return;
        }

        var patient = ResolvePatient();
        if (patient == null) { InlineError = "Select a patient from the list first."; return; }

        var res = await _appointments.BookAsync(new BookAppointmentCommand(
            patient.Id,
            utcStart,
            duration,
            string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
            string.IsNullOrWhiteSpace(InternalNotes) ? null : InternalNotes.Trim(),
            IsWalkIn: false,
            AllowOverlapOverride,
            VisitType,
            IsFollowUp ? FollowUpOfConsultationId : null));

        if (!res.IsSuccess) { InlineError = res.Error!.Message; return; }
        IsOpen = false;
        SetInfo($"Appointment booked for {localDate:dd MMM yyyy} at {time:hh\\:mm tt}.");
        if (Saved != null) await Saved(BookingDate.Value);
    }

    [RelayCommand]
    public void Cancel()
    {
        IsOpen = false;
        InlineError = null;
    }
}
