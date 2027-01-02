using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class AppointmentRow(
    Guid id,
    Guid patientId,
    string timeRange,
    string patientName,
    string status,
    string chiefComplaint,
    bool isFinalized,
    string? overdueLabel = null,
    string? internalNotes = null,
    string visitType = "FIRST_VISIT",
    Guid? followUpOfConsultationId = null,
    string? unpaidDueLabel = null) : ObservableObject
{
    public Guid Id { get; } = id;
    public Guid PatientId { get; } = patientId;
    public string TimeRange { get; } = timeRange;
    public string PatientName { get; } = patientName;
    public string Status { get; } = status;
    public string ChiefComplaint { get; } = chiefComplaint;
    public bool IsFinalized { get; } = isFinalized;
    public string? OverdueLabel { get; } = overdueLabel;
    public string? InternalNotes { get; } = internalNotes;
    public string VisitType { get; } = visitType;
    public Guid? FollowUpOfConsultationId { get; } = followUpOfConsultationId;
    public string? UnpaidDueLabel { get; } = unpaidDueLabel;
    public bool HasUnpaidDue => !string.IsNullOrWhiteSpace(UnpaidDueLabel);
    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private bool _isExpanded;
    public bool ShowExpandedActions => IsExpanded && HasLeftActions;
    public string ChevronGlyph => IsExpanded ? "▴" : "▾";

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowExpandedActions));
        OnPropertyChanged(nameof(ChevronGlyph));
    }

    public bool IsOverdue => !string.IsNullOrEmpty(OverdueLabel);
    public bool CanConfirm => Status == "SCHEDULED";
    public bool CanCheckIn => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanReschedule => Status is "SCHEDULED" or "CONFIRMED" || (Status == "CHECKED_IN" && !IsFinalized);
    public bool CanNoShow => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanCancel => Status is "SCHEDULED" or "CONFIRMED" || (Status == "CHECKED_IN" && !IsFinalized);
    public bool CanDelete => !IsFinalized;
    public bool CanOpenConsult => Status is "SCHEDULED" or "CONFIRMED" or "CHECKED_IN";
    public bool HasLeftActions => CanConfirm || CanCheckIn || CanReschedule || CanNoShow || CanCancel || CanDelete;
    public bool HasAnyAction => HasLeftActions || CanOpenConsult;
    public bool ShowDivider => (CanConfirm || CanCheckIn || CanReschedule) && (CanNoShow || CanCancel || CanDelete);
    public string ConsultButtonLabel => IsFinalized ? "View Record →" : "Open Consult →";
}
public sealed record ReminderRow(Guid OutboxId, string Recipient, string Summary);
public sealed record PatientOption(Guid Id, string Display)
{
    public override string ToString() => Display;
}

public partial class AppointmentsViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointments;
    private readonly IPatientService _patients;

    [ObservableProperty] private DateTime? _selectedDate = DateTime.Today;

    public ObservableCollection<AppointmentRow> Schedule { get; } = [];
    public ObservableCollection<ReminderRow> Reminders { get; } = [];

    public event Func<Guid, Task>? OpenConsultationRequested;
    public event Func<Task>? WalkInRequested;
    public event Func<DateTime?, Task>? BookModalRequested;
    public event Func<AppointmentRow, DateTime, Task>? RescheduleModalRequested;

    public AppointmentsViewModel(IAppointmentService appointments, IPatientService patients)
    {
        _appointments = appointments;
        _patients = patients;
    }

    partial void OnSelectedDateChanged(DateTime? value) => _ = LoadAsync();

    [RelayCommand]
    public void ToggleExpand(AppointmentRow row)
    {
        if (!row.HasLeftActions) return;
        var next = !row.IsExpanded;
        foreach (var item in Schedule)
            if (!ReferenceEquals(item, row) && item.IsExpanded)
                item.IsExpanded = false;
        row.IsExpanded = next;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var date = DateOnly.FromDateTime(SelectedDate ?? DateTime.Today);
            var patientPage = await _patients.SearchAsync(null, 1, 500, false);
            var pMap = patientPage.Items.ToDictionary(p => p.Id);
            var unpaidBalances = await _patients.GetUnpaidBalancesByPatientAsync();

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
                    p?.FullName ?? "Unknown",
                    a.Status,
                    string.IsNullOrWhiteSpace(a.ChiefComplaint) ? "—" : a.ChiefComplaint,
                    a.Consultation?.Status == "FINALIZED",
                    AppointmentTiming.GetOverdueLabel(a.Status, a.ScheduledEndUtc, nowUtc),
                    a.InternalNotes,
                    a.Consultation?.VisitType ?? a.VisitType,
                    a.Consultation?.FollowUpOfConsultationId ?? a.FollowUpOfConsultationId,
                    unpaidBalances.TryGetValue(a.PatientId, out var bal)
                        ? $"{ScaledMath.FormatMoney(bal.AmountMinor, bal.CurrencyCode)} due"
                        : null));
            }

            var rems = await _appointments.GetTodaysRemindersAsync();
            Reminders.Clear();
            foreach (var r in rems)
            {
                var summary = r.TemplateCode.Replace("APPT_", "");
                Reminders.Add(new ReminderRow(r.Id, r.RecipientAddress ?? "—", summary));
            }
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading appointments"));
        }
    }

    [RelayCommand]
    public async Task StartWalkInAsync()
    {
        if (WalkInRequested != null)
            await WalkInRequested();
    }

    [RelayCommand]
    public async Task OpenBookModalAsync()
    {
        if (BookModalRequested != null)
            await BookModalRequested(SelectedDate ?? DateTime.Today);
    }

    [RelayCommand]
    public async Task OpenRescheduleAsync(AppointmentRow row)
    {
        if (!row.CanReschedule || RescheduleModalRequested == null) return;
        await RescheduleModalRequested(row, SelectedDate ?? DateTime.Today);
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

    [RelayCommand]
    public async Task DeleteAppointmentAsync(AppointmentRow row)
    {
        var extra = row.Status == "CHECKED_IN" ? " Its draft consultation will also be removed." : "";
        var ok = await ConfirmAsync(
            "Delete Appointment?",
            $"Permanently delete the appointment for {row.PatientName} ({row.TimeRange})?{extra}",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _appointments.DeleteAsync(row.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo("Appointment deleted.");
        await LoadAsync();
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
            SetError(FriendlyErrors.DescribeAndLog(ex, "opening the WhatsApp link"));
        }
        await LoadAsync();
    }
}
