using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly AppUpdateService _updates;
    private bool _updateBannerDismissed;
    private string? _notifiedReadyVersion;

    public DashboardViewModel Dashboard { get; }
    public AppointmentsViewModel Appointments { get; }
    public PatientsViewModel Patients { get; }
    public ConsultationViewModel Consultation { get; }
    public InventoryViewModel Inventory { get; }
    public AnalyticsViewModel Analytics { get; }
    public SettingsViewModel Settings { get; }
    public ToastHostViewModel Toasts { get; } = new();
    public ConfirmDialogViewModel ConfirmDialog { get; } = new();
    public WalkInDialogViewModel WalkInDialog { get; }

    [ObservableProperty] private string _activeSection = "Dashboard";
    [ObservableProperty] private ViewModelBase _currentView;
    [ObservableProperty] private string _clinicName = "MedLedger Clinic";
    [ObservableProperty] private Bitmap? _clinicLogoBitmap;
    [ObservableProperty] private WindowIcon? _appWindowIcon;
    [ObservableProperty] private bool _showBackupBanner;
    [ObservableProperty] private string _backupBannerText = "";
    [ObservableProperty] private string _appVersionLabel = "Local SQLite • v1.0.0";
    [ObservableProperty] private bool _showUpdateBanner;
    [ObservableProperty] private string _updateBannerText = "";
    [ObservableProperty] private bool _isUpdateReadyToRestart;
    [ObservableProperty] private double _zoomScale = 1.0;

    private const double MinZoom = 0.8;
    private const double MaxZoom = 1.5;
    public const double ZoomStep = 0.1;
    private const string UiZoomSettingKey = "ui_zoom_scale";

    public bool HasClinicLogo => ClinicLogoBitmap != null;

    public bool IsDashboardActive => ActiveSection == "Dashboard";
    public bool IsAppointmentsActive => ActiveSection is "Appointments" or "Consultation";
    public bool IsPatientsActive => ActiveSection == "Patients";
    public bool IsInventoryActive => ActiveSection == "Inventory";
    public bool IsAnalyticsActive => ActiveSection == "Analytics";
    public bool IsSettingsActive => ActiveSection == "Settings";

    public MainWindowViewModel(
        ISettingsService settings,
        IPatientService patients,
        IAppointmentService appointments,
        IAppPaths paths,
        AppUpdateService updates,
        DashboardViewModel dashboard,
        AppointmentsViewModel appointmentsVm,
        PatientsViewModel patientsVm,
        ConsultationViewModel consultation,
        InventoryViewModel inventory,
        AnalyticsViewModel analytics,
        SettingsViewModel settingsVm)
    {
        _settings = settings;
        _paths = paths;
        _updates = updates;
        AppVersionLabel = $"Local SQLite • v{updates.CurrentVersion}";
        _updates.StateChanged += OnUpdateStateChanged;
        Dashboard = dashboard;
        Appointments = appointmentsVm;
        Patients = patientsVm;
        Consultation = consultation;
        Inventory = inventory;
        Analytics = analytics;
        Settings = settingsVm;
        WalkInDialog = new WalkInDialogViewModel(patients, appointments, settings);
        _currentView = dashboard;

        Dashboard.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        Dashboard.NavigateRequested += async section => await NavigateAsync(section);
        Dashboard.WalkInRequested += async () => await WalkInDialog.OpenAsync();
        Appointments.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        Appointments.WalkInRequested += async () => await WalkInDialog.OpenAsync();
        Patients.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        WalkInDialog.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        Consultation.BackRequested += async () => await NavigateAsync("Appointments");
        Settings.SettingsChanged += async () => await RefreshHeaderAsync();

        foreach (var vm in new ViewModelBase[] { this, dashboard, appointmentsVm, patientsVm, consultation, inventory, analytics, settingsVm, WalkInDialog })
        {
            vm.NotificationRaised += (msg, isError) => Toasts.Show(msg, isError);
            vm.ConfirmationHandler = req => ConfirmDialog.ShowAsync(req);
        }
    }

    public async Task InitializeAsync()
    {
        var savedZoom = await _settings.GetAsync(UiZoomSettingKey, "1.0");
        if (double.TryParse(savedZoom, System.Globalization.CultureInfo.InvariantCulture, out var z))
            ZoomScale = Math.Clamp(Math.Round(z, 1), MinZoom, MaxZoom);

        await RefreshHeaderAsync();
        await Dashboard.LoadAsync();
        _ = _updates.CheckAndDownloadAsync(silent: true);
    }

    private void OnUpdateStateChanged(UpdateState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AppVersionLabel = $"Local SQLite • v{state.CurrentVersion}";
            IsUpdateReadyToRestart = state.IsReadyToRestart;

            if (state.IsReadyToRestart)
            {
                UpdateBannerText = state.StatusText;
                if (_notifiedReadyVersion != state.TargetVersion)
                {
                    _notifiedReadyVersion = state.TargetVersion;
                    _updateBannerDismissed = false;
                    ShowUpdateBanner = true;
                    SetInfo($"Update v{state.TargetVersion} is ready — click Restart & Update.");
                }
                else if (!_updateBannerDismissed)
                {
                    ShowUpdateBanner = true;
                }
            }
            else if (state.IsUpdateAvailable)
            {
                UpdateBannerText = state.StatusText;
                if (!_updateBannerDismissed)
                    ShowUpdateBanner = true;
            }
            else
            {
                ShowUpdateBanner = false;
            }
        });
    }

    [RelayCommand]
    public void ApplyUpdateAndRestart() => _updates.ApplyAndRestart();

    [RelayCommand]
    public void DismissUpdateBanner()
    {
        _updateBannerDismissed = true;
        ShowUpdateBanner = false;
    }

    public async Task AdjustZoomAsync(double delta)
    {
        var next = Math.Clamp(Math.Round(ZoomScale + delta, 1), MinZoom, MaxZoom);
        if (Math.Abs(next - ZoomScale) < 0.001) return;
        await ApplyZoomAsync(next);
    }

    public Task ResetZoomAsync()
        => Math.Abs(ZoomScale - 1.0) < 0.001 ? Task.CompletedTask : ApplyZoomAsync(1.0);

    private async Task ApplyZoomAsync(double scale)
    {
        ZoomScale = scale;
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [UiZoomSettingKey] = scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    public async Task RefreshHeaderAsync()
    {
        var name = await _settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic");
        ClinicName = string.IsNullOrWhiteSpace(name) ? "MedLedger Clinic" : name;

        var logoRel = await _settings.GetAsync(SettingsKeys.ClinicLogoPath, "");
        ClinicLogoBitmap?.Dispose();
        ClinicLogoBitmap = null;
        AppWindowIcon = null;
        if (!string.IsNullOrWhiteSpace(logoRel))
        {
            var abs = Path.IsPathRooted(logoRel) ? logoRel : _paths.ResolveRelative(logoRel);
            if (File.Exists(abs))
            {
                try
                {
                    using var s1 = File.OpenRead(abs);
                    var bmp = new Bitmap(s1);
                    ClinicLogoBitmap = bmp;
                    AppWindowIcon = new WindowIcon(bmp);
                }
                catch { }
            }
        }
        OnPropertyChanged(nameof(HasClinicLogo));

        var dismissed = await _settings.GetAsync("backup_banner_dismissed", "false");
        if (string.Equals(dismissed, "true", StringComparison.OrdinalIgnoreCase))
        {
            ShowBackupBanner = false;
            return;
        }

        var lastBackup = await _settings.GetAsync(SettingsKeys.LastBackupAt, "");
        if (string.IsNullOrWhiteSpace(lastBackup))
        {
            ShowBackupBanner = true;
            BackupBannerText = "No local backup created yet. Open Settings → Backup & Restore to save a .zip backup.";
        }
        else if (DateTimeOffset.TryParse(lastBackup, out var dt) && (DateTimeOffset.UtcNow - dt).TotalDays > 7)
        {
            ShowBackupBanner = true;
            BackupBannerText = $"Last backup was {(int)(DateTimeOffset.UtcNow - dt).TotalDays} days ago. Consider creating a fresh backup.";
        }
        else
        {
            ShowBackupBanner = false;
        }
    }

    partial void OnActiveSectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsDashboardActive));
        OnPropertyChanged(nameof(IsAppointmentsActive));
        OnPropertyChanged(nameof(IsPatientsActive));
        OnPropertyChanged(nameof(IsInventoryActive));
        OnPropertyChanged(nameof(IsAnalyticsActive));
        OnPropertyChanged(nameof(IsSettingsActive));
    }

    [RelayCommand]
    public async Task DismissBackupBannerAsync()
    {
        ShowBackupBanner = false;
        await _settings.SaveAsync(new Dictionary<string, string> { ["backup_banner_dismissed"] = "true" });
    }

    [RelayCommand]
    public async Task NavigateAsync(string section)
    {
        ActiveSection = section;
        switch (section)
        {
            case "Dashboard":
                CurrentView = Dashboard;
                await Dashboard.LoadAsync();
                break;
            case "Appointments":
                CurrentView = Appointments;
                await Appointments.LoadAsync();
                break;
            case "Patients":
                CurrentView = Patients;
                await Patients.LoadAsync();
                break;
            case "Inventory":
                CurrentView = Inventory;
                await Inventory.LoadAsync();
                break;
            case "Analytics":
                CurrentView = Analytics;
                await Analytics.LoadAsync();
                break;
            case "Settings":
                CurrentView = Settings;
                await Settings.LoadAsync();
                break;
            case "Consultation":
                CurrentView = Consultation;
                break;
        }
    }

    public async Task OpenConsultationAsync(Guid appointmentId)
    {
        ActiveSection = "Consultation";
        CurrentView = Consultation;
        await Consultation.OpenAppointmentAsync(appointmentId);
    }
}
