using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record DashboardQueueRow(Guid AppointmentId, string TimeLabel, string PatientCode, string PatientName, string Status, string ChiefComplaint, bool IsFinalized = false, string? OverdueLabel = null)
{
    public bool IsOverdue => !string.IsNullOrEmpty(OverdueLabel);
    public bool CanCheckIn => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanNoShow => Status is "SCHEDULED" or "CONFIRMED";
    public bool CanOpenConsult => Status is not ("CANCELLED" or "NO_SHOW");
    public string ActionLabel => IsFinalized ? "View" : "Consult";
}
public sealed record DashboardStockRow(Guid MedicineId, string Name, string BalanceText, string Status, string DisplayStatus);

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
    [ObservableProperty] private int _pendingRemindersCount;
    [ObservableProperty] private string _todayLabel = DateTime.Now.ToString("dddd, dd MMM yyyy");

    public ObservableCollection<DashboardQueueRow> Queue { get; } = [];
    public ObservableCollection<DashboardStockRow> StockAttention { get; } = [];

    public event Func<Guid, Task>? OpenConsultationRequested;
    public event Func<Task>? WalkInRequested;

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
            var patientPage = await _patients.SearchAsync(null, 1, 500, true);
            var patientMap = patientPage.Items.ToDictionary(p => p.Id);

            TodaysApptCount = appts.Count(a => a.Status is not ("CANCELLED" or "NO_SHOW"));
            CheckedInCount = appts.Count(a => a.Status == "CHECKED_IN" && a.Consultation?.Status != "FINALIZED");
            PendingRemindersCount = reminders.Count;

            var nowUtc = DateTimeOffset.UtcNow;
            Queue.Clear();
            foreach (var a in appts
                .Where(x => x.Status is not ("CANCELLED" or "NO_SHOW") && x.Consultation?.Status != "FINALIZED")
                .OrderByDescending(x => x.ScheduledStartUtc))
            {
                patientMap.TryGetValue(a.PatientId, out var p);
                var startLocal = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(a.ScheduledStartUtc), TimeZoneInfo.Local);
                var isFinalized = a.Consultation?.Status == "FINALIZED";
                Queue.Add(new DashboardQueueRow(
                    a.Id,
                    startLocal.ToString("HH:mm"),
                    p?.PatientCode ?? "—",
                    p?.FullName ?? "Unknown",
                    isFinalized ? "FINALIZED" : a.Status,
                    string.IsNullOrWhiteSpace(a.ChiefComplaint) ? "General visit" : a.ChiefComplaint,
                    isFinalized,
                    AppointmentTiming.GetOverdueLabel(a.Status, a.ScheduledEndUtc, nowUtc)));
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
                        m.Id,
                        string.IsNullOrWhiteSpace(m.BrandName) ? m.GenericName : $"{m.GenericName} ({m.BrandName})",
                        ScaledMath.FormatQuantity(m.CurrentQuantityMilli, m.BaseUnit),
                        st,
                        StockStatus.ToDisplayLabel(st)));
                }
            }
        }
        catch (Exception ex)
        {
            SetError($"Failed to load dashboard: {ex.Message}");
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
        if (!row.IsFinalized && row.Status != "CHECKED_IN")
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
}
