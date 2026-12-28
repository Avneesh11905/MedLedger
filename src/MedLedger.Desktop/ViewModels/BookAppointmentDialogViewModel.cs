using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;

namespace MedLedger.Desktop.ViewModels;

public partial class BookAppointmentDialogViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointments;
    private readonly IPatientService _patients;
    private Guid? _reschedulingId;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isRescheduling;
    [ObservableProperty] private PatientOption? _selectedPatientOption;
    [ObservableProperty] private string _patientSearchText = "";
    [ObservableProperty] private DateTime? _bookingDate = DateTime.Today;
    [ObservableProperty] private TimeSpan? _startTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
    [ObservableProperty] private int _durationMinutes = 15;
    [ObservableProperty] private string _chiefComplaint = "";
    [ObservableProperty] private bool _allowOverlapOverride;
    [ObservableProperty] private string? _inlineError;

    public ObservableCollection<PatientOption> PatientOptions { get; } = [];

    public bool IsBookingNew => !IsRescheduling;
    public string DialogTitle => IsRescheduling ? "Reschedule Appointment" : "Book Appointment";
    public string DialogSubtitle => IsRescheduling
        ? "Pick a new date, time, or duration for this appointment."
        : "Choose a patient, date, and time slot to schedule an appointment.";
    public string SaveButtonLabel => IsRescheduling ? "Save Reschedule" : "Save Booking";

    public event Func<DateTime, Task>? Saved;

    public BookAppointmentDialogViewModel(IAppointmentService appointments, IPatientService patients)
    {
        _appointments = appointments;
        _patients = patients;
    }

    partial void OnIsReschedulingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBookingNew));
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(DialogSubtitle));
        OnPropertyChanged(nameof(SaveButtonLabel));
    }

    public async Task OpenForNewAsync(DateTime? defaultDate = null)
    {
        await LoadPatientsAsync();
        IsRescheduling = false;
        _reschedulingId = null;
        BookingDate = defaultDate ?? DateTime.Today;
        SelectedPatientOption = PatientOptions.FirstOrDefault();
        PatientSearchText = SelectedPatientOption?.Display ?? "";
        StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
        DurationMinutes = 15;
        ChiefComplaint = "";
        AllowOverlapOverride = false;
        InlineError = null;
        IsOpen = true;
    }

    public async Task OpenForPatientAsync(Guid patientId, DateTime? defaultDate = null)
    {
        await LoadPatientsAsync();
        IsRescheduling = false;
        _reschedulingId = null;
        BookingDate = defaultDate ?? DateTime.Today;
        var match = PatientOptions.FirstOrDefault(x => x.Id == patientId);
        SelectedPatientOption = match;
        PatientSearchText = match?.Display ?? "";
        StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
        DurationMinutes = 15;
        ChiefComplaint = "";
        AllowOverlapOverride = false;
        InlineError = null;
        IsOpen = true;
    }

    public async Task OpenForRescheduleAsync(AppointmentRow row, DateTime currentDate)
    {
        await LoadPatientsAsync();
        IsRescheduling = true;
        _reschedulingId = row.Id;
        BookingDate = currentDate;
        var match = PatientOptions.FirstOrDefault(x => x.Id == row.PatientId);
        SelectedPatientOption = match;
        PatientSearchText = match?.Display ?? row.PatientName;
        ChiefComplaint = row.ChiefComplaint == "—" ? "" : row.ChiefComplaint;
        AllowOverlapOverride = false;
        InlineError = null;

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
            var rRes = await _appointments.RescheduleAsync(_reschedulingId.Value, utcStart, utcStart.AddMinutes(duration), AllowOverlapOverride);
            if (!rRes.IsSuccess) { InlineError = rRes.Error!.Message; return; }
            IsOpen = false;
            SetInfo($"Appointment rescheduled to {localDate:dd MMM yyyy} at {time:hh\\:mm tt}.");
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
            null,
            IsWalkIn: false,
            AllowOverlapOverride));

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
