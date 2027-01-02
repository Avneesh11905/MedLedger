using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record DashboardQueueRow(
    Guid AppointmentId,
    string TimeLabel,
    string PatientName,
    string Status,
    string ChiefComplaint,
    string? OverdueLabel = null,
    string VisitType = "FIRST_VISIT",
    bool IsNextUp = false,
    string? WaitingLabel = null)
{
    public bool IsFollowUp => string.Equals(VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase);
    public bool IsOverdue => !string.IsNullOrEmpty(OverdueLabel);
    public bool HasWaitingLabel => !string.IsNullOrEmpty(WaitingLabel);
    public bool CanCheckIn => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanNoShow => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanOpenConsult => Status is not ("CANCELLED" or "NO_SHOW");
    public string ActionLabel => "Consult";
}
public sealed record DashboardStockRow(string Name, string BalanceText, string Status, string DisplayStatus, Guid MedicineId = default);

public partial class DashboardViewModel : ViewModelBase
{
    private readonly IAppointmentService _appointments;
    private readonly IInventoryService _inventory;
    private readonly IPatientService _patients;

    [ObservableProperty] private int _todaysApptCount;
    [ObservableProperty] private int _checkedInCount;
    [ObservableProperty] private int _lowStockCount;
    [ObservableProperty] private int _criticalCount;
    [ObservableProperty] private int _outOfStockCount;
    public int LowOrCriticalCount => LowStockCount + CriticalCount;
    partial void OnLowStockCountChanged(int value) => OnPropertyChanged(nameof(LowOrCriticalCount));
    partial void OnCriticalCountChanged(int value) => OnPropertyChanged(nameof(LowOrCriticalCount));
    [ObservableProperty] private int _pendingRemindersCount;
    [ObservableProperty] private string _todayLabel = DateTime.Now.ToString("dddd, dd MMM yyyy");

    public ObservableCollection<DashboardQueueRow> Queue { get; } = [];
    public ObservableCollection<DashboardStockRow> StockAttention { get; } = [];

    public event Func<Guid, Task>? OpenConsultationRequested;
    public event Func<Guid, Task>? OpenMedicineRequested;
    public event Func<Task>? WalkInRequested;
    public event Func<Task>? BookAppointmentRequested;
    public event Func<Task>? OpenAppointmentsRequested;
    public event Func<string, Task>? OpenInventoryFilterRequested;
    public event Action<int>? PendingRemindersChanged;

    partial void OnPendingRemindersCountChanged(int value) => PendingRemindersChanged?.Invoke(value);

    public DashboardViewModel(IAppointmentService appointments, IInventoryService inventory, IPatientService patients)
    {
        _appointments = appointments;
        _inventory = inventory;
        _patients = patients;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            TodayLabel = DateTime.Now.ToString("dddd, dd MMM yyyy");
            var today = DateOnly.FromDateTime(DateTime.Now);
            var appts = await _appointments.GetScheduleAsync(today);
            var reminders = await _appointments.GetTodaysRemindersAsync();
            var meds = await _inventory.SearchMedicinesAsync(null, null, false);

            TodaysApptCount = appts.Count(a => a.Status is not ("CANCELLED" or "NO_SHOW"));
            CheckedInCount = appts.Count(a => a.Status == "CHECKED_IN" && a.Consultation?.Status != "FINALIZED");
            PendingRemindersCount = reminders.Count;

            var nowUtc = DateTimeOffset.UtcNow;
            var ordered = appts
                .Where(x => x.Status is not ("CANCELLED" or "NO_SHOW") && x.Consultation?.Status != "FINALIZED")
                .OrderBy(x => x.Status == "CHECKED_IN" ? 0 : 1)
                .ThenBy(x => x.ScheduledStartUtc)
                .ToList();

            Queue.Clear();
            for (var i = 0; i < ordered.Count; i++)
            {
                var a = ordered[i];
                var startLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledStartUtc), TimeZoneInfo.Local);
                string? waitingLabel = null;
                if (a.Status == "CHECKED_IN" && !string.IsNullOrWhiteSpace(a.UpdatedAt))
                {
                    var checkedInUtc = UtcTime.ParseUtc(a.UpdatedAt);
                    var mins = (int)(nowUtc - checkedInUtc).TotalMinutes;
                    if (mins >= 1 && mins < 720)
                        waitingLabel = $"Waiting {mins}m";
                }

                Queue.Add(new DashboardQueueRow(
                    a.Id,
                    startLocal.ToString("HH:mm"),
                    a.Patient?.FullName ?? "Unknown",
                    a.Status,
                    string.IsNullOrWhiteSpace(a.ChiefComplaint) ? "General visit" : a.ChiefComplaint,
                    AppointmentTiming.GetOverdueLabel(a.Status, a.ScheduledEndUtc, nowUtc),
                    a.Consultation?.VisitType ?? a.VisitType,
                    IsNextUp: i == 0,
                    WaitingLabel: waitingLabel));
            }

            LowStockCount = 0;
            CriticalCount = 0;
            OutOfStockCount = 0;
            StockAttention.Clear();

            foreach (var m in meds)
            {
                var st = StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli);
                if (st == StockStatus.LowStock) LowStockCount++;
                else if (st == StockStatus.Critical) CriticalCount++;
                else if (st == StockStatus.OutOfStock) OutOfStockCount++;

                if (st != StockStatus.InStock)
                {
                    StockAttention.Add(new DashboardStockRow(
                        string.IsNullOrWhiteSpace(m.BrandName) ? m.GenericName : $"{m.GenericName} ({m.BrandName})",
                        ScaledMath.FormatQuantity(m.CurrentQuantityMilli, m.BaseUnit),
                        st,
                        StockStatus.ToDisplayLabel(st),
                        m.Id));
                }
            }
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "loading the dashboard"));
        }
    }

    [RelayCommand]
    public async Task CheckInAsync(DashboardQueueRow row)
    {
        var res = await _appointments.UpdateStatusAsync(row.AppointmentId, "CHECKED_IN");
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"{row.PatientName} checked in.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task MarkNoShowAsync(DashboardQueueRow row)
    {
        var res = await _appointments.UpdateStatusAsync(row.AppointmentId, "NO_SHOW");
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"{row.PatientName} marked as no-show.");
        await LoadAsync();
    }

    [RelayCommand]
    public async Task OpenConsultationAsync(DashboardQueueRow row)
    {
        if (row.Status != "CHECKED_IN")
        {
            var checkIn = await _appointments.UpdateStatusAsync(row.AppointmentId, "CHECKED_IN");
            if (!checkIn.IsSuccess) { SetError(checkIn.Error!.Message); return; }
        }
        if (OpenConsultationRequested != null)
            await OpenConsultationRequested(row.AppointmentId);
    }

    [RelayCommand]
    public async Task StartWalkInAsync()
    {
        if (WalkInRequested != null)
            await WalkInRequested();
    }

    [RelayCommand]
    public async Task BookAppointmentAsync()
    {
        if (BookAppointmentRequested != null)
            await BookAppointmentRequested();
    }

    [RelayCommand]
    public async Task OpenAppointmentsAsync()
    {
        if (OpenAppointmentsRequested != null)
            await OpenAppointmentsRequested();
    }

    [RelayCommand]
    public async Task OpenInventoryFilterAsync(string statusFilter)
    {
        if (OpenInventoryFilterRequested != null)
            await OpenInventoryFilterRequested(statusFilter);
    }

    [RelayCommand]
    public async Task OpenMedicineAsync(DashboardStockRow row)
    {
        if (row.MedicineId != Guid.Empty && OpenMedicineRequested != null)
            await OpenMedicineRequested(row.MedicineId);
    }
}
