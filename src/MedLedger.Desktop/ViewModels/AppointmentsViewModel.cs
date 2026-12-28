using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record AppointmentRow(
    Guid Id,
    Guid PatientId,
    string TimeRange,
    string PatientCode,
    string PatientName,
    string Status,
    string ChiefComplaint,
    bool IsWalkIn,
    int Version,
    bool IsFinalized,
    string? OverdueLabel = null)
{
    public bool IsOverdue => !string.IsNullOrEmpty(OverdueLabel);
    public bool CanConfirm => Status == "SCHEDULED";
    public bool CanCheckIn => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanNoShow => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanCancel => Status is "SCHEDULED" or "CONFIRMED" || (Status == "CHECKED_IN" && !IsFinalized);
    public bool CanOpenConsult => Status is "SCHEDULED" or "CONFIRMED" or "CHECKED_IN";
    public bool HasLeftActions => CanConfirm || CanCheckIn || CanNoShow || CanCancel;
    public bool HasAnyAction => HasLeftActions || CanOpenConsult;
    public bool ShowDivider => (CanConfirm || CanCheckIn) && (CanNoShow || CanCancel);
    public string ConsultButtonLabel => IsFinalized ? "View Record →" : "Open Consult →";
}
public sealed record ReminderRow(Guid OutboxId, string TemplateCode, string Recipient, string Status, string Summary);
public sealed record PatientOption(Guid Id, string Display)
{
    public override string ToString() => Display;
}

public partial class AppointmentsViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointments;
    private readonly IPatientService _patients;

    [ObservableProperty] private DateTime? _selectedDate = DateTime.Today;
    [ObservableProperty] private DateTime? _bookingDate = DateTime.Today;
    [ObservableProperty] private bool _isBookOpen;
    [ObservableProperty] private PatientOption? _selectedPatientOption;
    [ObservableProperty] private TimeSpan? _startTime = new TimeSpan(DateTime.Now.Hour, DateTime.Now.Minute, 0);
    [ObservableProperty] private int _durationMinutes = 15;
    [ObservableProperty] private string _chiefComplaint = "";
    [ObservableProperty] private bool _allowOverlapOverride;

    public ObservableCollection<AppointmentRow> Schedule { get; } = [];
    public ObservableCollection<ReminderRow> Reminders { get; } = [];
    public ObservableCollection<PatientOption> PatientOptions { get; } = [];

    public event Func<Guid, Task>? OpenConsultationRequested;
    public event Func<Task>? WalkInRequested;

    public AppointmentsViewModel(IAppointmentService appointments, IPatientService patients)
    {
        _appointments = appointments;
        _patients = patients;
    }

    partial void OnSelectedDateChanged(DateTime? value) => _ = LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var date = DateOnly.FromDateTime(SelectedDate ?? DateTime.Today);
            var patientPage = await _patients.SearchAsync(null, 1, 500, false);
            var pMap = patientPage.Items.ToDictionary(p => p.Id);

            PatientOptions.Clear();
            foreach (var p in patientPage.Items.OrderBy(x => x.FullName))
                PatientOptions.Add(new PatientOption(p.Id, $"{p.PatientCode} — {p.FullName}"));

            var appts = await _appointments.GetScheduleAsync(date);
            var nowUtc = DateTimeOffset.UtcNow;
            Schedule.Clear();
            foreach (var a in appts
                .OrderBy(x => x.Status is "CANCELLED" or "NO_SHOW" || x.Consultation?.Status == "FINALIZED" ? 1 : 0)
                .ThenByDescending(x => x.ScheduledStartUtc))
            {
                pMap.TryGetValue(a.PatientId, out var p);
                var startLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledStartUtc), TimeZoneInfo.Local);
                var endLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledEndUtc), TimeZoneInfo.Local);
                Schedule.Add(new AppointmentRow(
                    a.Id, a.PatientId,
                    $"{startLocal:HH:mm}–{endLocal:HH:mm}",
                    p?.PatientCode ?? "—",
                    p?.FullName ?? "Unknown",
                    a.Status,
                    string.IsNullOrWhiteSpace(a.ChiefComplaint) ? "—" : a.ChiefComplaint,
                    a.IsWalkIn,
                    a.Version,
                    a.Consultation?.Status == "FINALIZED",
                    AppointmentTiming.GetOverdueLabel(a.Status, a.ScheduledEndUtc, nowUtc)));
            }

            var rems = await _appointments.GetTodaysRemindersAsync();
            Reminders.Clear();
            foreach (var r in rems)
            {
                var summary = r.TemplateCode.Replace("APPT_", "");
                Reminders.Add(new ReminderRow(r.Id, r.TemplateCode, r.RecipientAddress ?? "—", r.Status, summary));
            }
        }
        catch (Exception ex)
        {
            SetError($"Failed to load appointments: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task StartWalkInAsync()
    {
        if (WalkInRequested != null)
            await WalkInRequested();
    }

    [RelayCommand]
    public void OpenBookModal()
    {
        BookingDate = SelectedDate ?? DateTime.Today;
        SelectedPatientOption = PatientOptions.FirstOrDefault();
        StartTime = new TimeSpan(DateTime.Now.Hour, (DateTime.Now.Minute / 5) * 5, 0);
        DurationMinutes = 15;
        ChiefComplaint = "";
        AllowOverlapOverride = false;
        IsBookOpen = true;
    }

    public void OpenBookModalForPatient(Guid patientId)
    {
        OpenBookModal();
        var match = PatientOptions.FirstOrDefault(x => x.Id == patientId);
        if (match != null)
            SelectedPatientOption = match;
    }

    [RelayCommand]
    public void CloseBookModal() => IsBookOpen = false;

    [RelayCommand]
    public async Task BookAsync()
    {
        if (SelectedPatientOption == null) { SetError("Select a patient first."); return; }
        if (!BookingDate.HasValue) { SetError("Pick an appointment date."); return; }
        if (!StartTime.HasValue) { SetError("Pick a valid appointment time."); return; }

        var localDate = DateOnly.FromDateTime(BookingDate.Value);
        var time = TimeOnly.FromTimeSpan(StartTime.Value);
        var localDt = DateTime.SpecifyKind(localDate.ToDateTime(time), DateTimeKind.Unspecified);
        var utcStart = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localDt, TimeZoneInfo.Local), TimeSpan.Zero);

        var res = await _appointments.BookAsync(new BookAppointmentCommand(
            SelectedPatientOption.Id,
            utcStart,
            DurationMinutes <= 0 ? 15 : DurationMinutes,
            string.IsNullOrWhiteSpace(ChiefComplaint) ? null : ChiefComplaint.Trim(),
            null,
            IsWalkIn: false,
            AllowOverlapOverride));

        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SelectedDate = BookingDate.Value;
        SetInfo($"Appointment booked for {localDate:dd MMM yyyy} at {time:hh\\:mm tt}.");
        IsBookOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task ConfirmAsync(AppointmentRow row) => await ChangeStatusAsync(row.Id, "CONFIRMED");

    [RelayCommand]
    public async Task CheckInAsync(AppointmentRow row) => await ChangeStatusAsync(row.Id, "CHECKED_IN");

    [RelayCommand]
    public async Task CancelAsync(AppointmentRow row)
    {
        var extra = row.Status == "CHECKED_IN"
            ? " Any unsaved draft consultation will also be discarded."
            : "";
        var ok = await ConfirmAsync(
            "Cancel Appointment?",
            $"Cancel the appointment for {row.PatientName} ({row.TimeRange})?{extra} This cannot be undone.",
            confirmLabel: "Cancel Appointment",
            cancelLabel: "Keep Appointment");
        if (!ok) return;
        await ChangeStatusAsync(row.Id, "CANCELLED");
    }

    [RelayCommand]
    public async Task NoShowAsync(AppointmentRow row)
    {
        var ok = await ConfirmAsync(
            "Mark as No Show?",
            $"Mark {row.PatientName} ({row.TimeRange}) as a No Show? This cannot be undone.",
            confirmLabel: "Mark No Show",
            cancelLabel: "Keep Appointment");
        if (!ok) return;
        await ChangeStatusAsync(row.Id, "NO_SHOW");
    }

    private async Task ChangeStatusAsync(Guid id, string status)
    {
        var res = await _appointments.UpdateStatusAsync(id, status);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Appointment updated to {status}.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task OpenConsultationAsync(AppointmentRow row)
    {
        if (row.Status != "CHECKED_IN")
        {
            var res = await _appointments.UpdateStatusAsync(row.Id, "CHECKED_IN");
            if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        }
        if (OpenConsultationRequested != null)
            await OpenConsultationRequested(row.Id);
    }

    [RelayCommand]
    public async Task SendWhatsAppReminderAsync(ReminderRow row)
    {
        var res = await _appointments.OpenPatientWhatsAppLinkAsync(row.OutboxId);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        try
        {
            DesktopShell.OpenUrlOrFile(res.Value!);
            SetInfo($"Opened WhatsApp link for {row.Recipient} and marked SENT_MANUAL.");
        }
        catch (Exception ex)
        {
            SetError($"Could not open browser for WhatsApp link: {ex.Message}");
        }
        await LoadAsync();
    }
}
