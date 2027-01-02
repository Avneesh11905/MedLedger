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

    public DashboardViewModel Dashboard { get; }
    public AppointmentsViewModel Appointments { get; }
    public PatientsViewModel Patients { get; }
    public ConsultationViewModel Consultation { get; }
    public InventoryViewModel Inventory { get; }
    public SuppliersViewModel Suppliers { get; }
    public TreatmentsViewModel Treatments { get; }
    public AnalyticsViewModel Analytics { get; }
    public SettingsViewModel Settings { get; }
    public ToastHostViewModel Toasts { get; } = new();
    public ConfirmDialogViewModel ConfirmDialog { get; } = new();
    public MedicineEntryDialogViewModel MedicineEntryDialog { get; } = new();
    public PdfPreviewDialogViewModel PdfPreview { get; } = new();
    public SampleCsvDialogViewModel SampleCsvDialog { get; }
    public BookAppointmentDialogViewModel BookAppointmentDialog { get; }
    public WalkInDialogViewModel WalkInDialog { get; }
    public SetupWizardDialogViewModel SetupWizard { get; }

    [ObservableProperty] private string _activeSection = "Dashboard";
    [ObservableProperty] private ViewModelBase _currentView;
    [ObservableProperty] private string _clinicName = "MedLedger Clinic";
    [ObservableProperty] private Bitmap? _clinicLogoBitmap;
    [ObservableProperty] private string _clinicLogoBadgeBackground = "#1E293B";
    [ObservableProperty] private WindowIcon? _appWindowIcon;
    [ObservableProperty] private bool _showBackupBanner;
    [ObservableProperty] private string _backupBannerText = "";
    [ObservableProperty] private string _appVersionLabel = "MedLedger • v1.0.0";
    [ObservableProperty] private bool _isUpdateDownloading;
    [ObservableProperty] private bool _isUpdateReadyToRestart;
    [ObservableProperty] private double _zoomScale = 1.0;
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private int _pendingRemindersCount;

    public bool HasPendingReminders => PendingRemindersCount > 0;
    public string ThemeToggleLabel => IsDarkTheme ? "Light Mode" : "Dark Mode";

    partial void OnIsDarkThemeChanged(bool value) => OnPropertyChanged(nameof(ThemeToggleLabel));
    partial void OnPendingRemindersCountChanged(int value) => OnPropertyChanged(nameof(HasPendingReminders));

    private const double MinZoom = 0.8;
    private const double MaxZoom = 1.5;
    public const double ZoomStep = 0.1;
    private const string UiZoomSettingKey = "ui_zoom_scale";

    public bool HasClinicLogo => ClinicLogoBitmap != null;

    public string ActiveSectionLabel => ActiveSection == "Analytics" ? "Reports" : ActiveSection;
    public bool IsDashboardActive => ActiveSection == "Dashboard";
    public bool IsAppointmentsActive => ActiveSection is "Appointments" or "Consultation";
    public bool IsPatientsActive => ActiveSection == "Patients";
    public bool IsInventoryActive => ActiveSection == "Inventory";
    public bool IsSuppliersActive => ActiveSection == "Suppliers";
    public bool IsTreatmentsActive => ActiveSection == "Treatments";
    public bool IsAnalyticsActive => ActiveSection == "Analytics";
    public bool IsSettingsActive => ActiveSection == "Settings";

    public MainWindowViewModel(
        ISettingsService settings,
        IPatientService patients,
        IAppointmentService appointments,
        IAppPaths paths,
        IFileDialogService dialogs,
        AppUpdateService updates,
        DashboardViewModel dashboard,
        AppointmentsViewModel appointmentsVm,
        PatientsViewModel patientsVm,
        ConsultationViewModel consultation,
        InventoryViewModel inventory,
        SuppliersViewModel suppliers,
        TreatmentsViewModel treatments,
        AnalyticsViewModel analytics,
        SettingsViewModel settingsVm)
    {
        _settings = settings;
        _paths = paths;
        _updates = updates;
        AppVersionLabel = $"MedLedger • v{updates.CurrentVersion}";
        AppWindowIcon = ClinicIconHelper.LoadDefaultWindowIcon();
        _updates.StateChanged += OnUpdateStateChanged;
        Dashboard = dashboard;
        Appointments = appointmentsVm;
        Patients = patientsVm;
        Consultation = consultation;
        Inventory = inventory;
        Suppliers = suppliers;
        Treatments = treatments;
        Analytics = analytics;
        Settings = settingsVm;
        BookAppointmentDialog = new BookAppointmentDialogViewModel(appointments, patients, settings);
        SampleCsvDialog = new SampleCsvDialogViewModel(dialogs);
        WalkInDialog = new WalkInDialogViewModel(patients, appointments, settings);
        SetupWizard = new SetupWizardDialogViewModel(settings, paths, dialogs);
        _currentView = dashboard;

        Dashboard.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        Dashboard.OpenMedicineRequested += async medId => await OpenMedicineInInventoryAsync(medId);
        Dashboard.PendingRemindersChanged += count => PendingRemindersCount = count;
        Dashboard.WalkInRequested += async () => await WalkInDialog.OpenAsync();
        Dashboard.BookAppointmentRequested += async () => await BookAppointmentDialog.OpenForNewAsync(DateTime.Today);
        Dashboard.OpenAppointmentsRequested += async () =>
        {
            Appointments.SelectedDate = DateTime.Today;
            await NavigateAsync("Appointments");
        };
        Dashboard.OpenInventoryFilterRequested += async filter => await OpenInventoryFilterAsync(filter);
        Appointments.Reminders.CollectionChanged += (_, _) =>
        {
            if (ActiveSection == "Appointments")
                PendingRemindersCount = Appointments.Reminders.Count;
        };
        Appointments.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        Appointments.WalkInRequested += async () => await WalkInDialog.OpenAsync();
        Appointments.BookModalRequested += async defaultDate => await BookAppointmentDialog.OpenForNewAsync(defaultDate);
        Appointments.RescheduleModalRequested += async (row, currentDate) => await BookAppointmentDialog.OpenForRescheduleAsync(row, currentDate);
        Patients.OpenConsultationRequested += async (apptId, tabIndex) => await OpenConsultationAsync(apptId, tabIndex);
        Patients.BookAppointmentRequested += async patientId => await BookAppointmentDialog.OpenForPatientAsync(patientId);
        BookAppointmentDialog.Saved += async savedDate =>
        {
            if (ActiveSection == "Appointments")
            {
                Appointments.SelectedDate = savedDate;
                await Appointments.LoadAsync();
            }
            else if (ActiveSection == "Patients")
            {
                await Patients.RefreshSelectedDetailsAsync();
            }
            else if (ActiveSection == "Dashboard")
            {
                await Dashboard.LoadAsync();
            }
        };
        WalkInDialog.OpenConsultationRequested += async apptId => await OpenConsultationAsync(apptId);
        SetupWizard.Completed += async () =>
        {
            await RefreshHeaderAsync();
            await Dashboard.LoadAsync();
        };
        Consultation.BackRequested += async () => await NavigateAsync("Appointments");
        Consultation.PreviewRequested += req => PdfPreview.ShowAsync(req);
        Consultation.MedicineEntryRequested += (title, draft, isEdit, catalog, extNames, cur) =>
            MedicineEntryDialog.ShowAsync(title, draft, isEdit, catalog, extNames, cur);
        MedicineEntryDialog.ExternalMedicineAdded = name => _ = Consultation.RememberExternalMedicineAsync(name);
        MedicineEntryDialog.ExternalMedicineRemoved = name => _ = Consultation.HideExternalMedicineAsync(name);
        Settings.SettingsChanged += async () => await RefreshHeaderAsync(syncShortcuts: true);
        Settings.TextSizeDeltaRequested += AdjustZoomAsync;
        Settings.TextSizeResetRequested += ResetZoomAsync;
        Toasts.SaveSupportBundleHandler = Settings.ExportSupportBundleAsync;
        Patients.SampleCsvPreviewHandler = SampleCsvDialog.Show;
        Inventory.SampleCsvPreviewHandler = SampleCsvDialog.Show;
        Suppliers.SampleCsvPreviewHandler = SampleCsvDialog.Show;
        Treatments.SampleCsvPreviewHandler = SampleCsvDialog.Show;

        foreach (var vm in new ViewModelBase[] { this, dashboard, appointmentsVm, patientsVm, consultation, inventory, suppliers, treatments, analytics, settingsVm, BookAppointmentDialog, WalkInDialog, SetupWizard, SampleCsvDialog })
        {
            vm.NotificationRaised += (msg, isError) => Toasts.Show(msg, isError);
            vm.ConfirmationHandler = req => ConfirmDialog.ShowAsync(req);
            vm.ChoiceConfirmationHandler = req => ConfirmDialog.ShowChoiceAsync(req);
        }
    }

    public async Task InitializeAsync()
    {
        var savedZoom = await _settings.GetAsync(UiZoomSettingKey, "1.0");
        if (double.TryParse(savedZoom, System.Globalization.CultureInfo.InvariantCulture, out var z))
            ZoomScale = Math.Clamp(Math.Round(z, 1), MinZoom, MaxZoom);
        Settings.TextSizePercentText = $"{Math.Round(ZoomScale * 100):0}%";

        var savedTheme = ThemeManager.Normalize(await _settings.GetAsync(ThemeManager.SettingKey, ThemeManager.Light));
        IsDarkTheme = savedTheme == ThemeManager.Dark;
        ThemeManager.ApplyTheme(savedTheme);

        await RefreshHeaderAsync(syncShortcuts: false);
        await Dashboard.LoadAsync();
        await CheckFirstRunSetupAsync();
        _ = Task.Run(() => AppBootstrap.RunDeferredMaintenanceAsync(Program.Services));
        _ = _updates.CheckAndDownloadAsync(silent: true);
    }

    private async Task CheckFirstRunSetupAsync()
    {
        var all = await _settings.GetAllAsync();
        string Get(string key) => all.TryGetValue(key, out var v) ? v : "";

        if (string.Equals(Get(SettingsKeys.OnboardingCompleted), "true", StringComparison.OrdinalIgnoreCase))
            return;

        // Avoid prompting existing clinics that already configured their profile before onboarding existed.
        // Note: SettingsService.GetAllAsync() injects defaults ("MedLedger Clinic" / "Dr.") when unset.
        var name = Get(SettingsKeys.ClinicName);
        var doctor = Get(SettingsKeys.DoctorName);
        var logo = Get(SettingsKeys.ClinicLogoPath);
        var hasCustomName = !string.IsNullOrWhiteSpace(name) && !string.Equals(name, "MedLedger Clinic", StringComparison.OrdinalIgnoreCase);
        var hasCustomDoctor = !string.IsNullOrWhiteSpace(doctor) && !string.Equals(doctor.Trim(), "Dr.", StringComparison.OrdinalIgnoreCase);
        var looksConfigured = hasCustomName || hasCustomDoctor || !string.IsNullOrWhiteSpace(logo);

        if (looksConfigured)
        {
            await _settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.OnboardingCompleted] = "true" });
            return;
        }

        var fee = decimal.TryParse(Get(SettingsKeys.DefaultConsultationFee), out var parsedFee) ? parsedFee : 0m;
        SetupWizard.Open(hasCustomName ? name : "", hasCustomDoctor ? doctor : "", fee);
    }

    private void OnUpdateStateChanged(UpdateState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AppVersionLabel = $"MedLedger • v{state.CurrentVersion}";
            IsUpdateDownloading = state.IsCheckingOrDownloading && state.IsUpdateAvailable;
            IsUpdateReadyToRestart = state.IsReadyToRestart;
        });
    }

    [RelayCommand]
    public void ApplyUpdateAndRestart() => _updates.ApplyAndRestart();

    [RelayCommand]
    public async Task ToggleThemeAsync()
    {
        var nextMode = IsDarkTheme ? ThemeManager.Light : ThemeManager.Dark;
        IsDarkTheme = nextMode == ThemeManager.Dark;
        ThemeManager.ApplyTheme(nextMode);
        CurrentView.RefreshThemeBindings();
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [ThemeManager.SettingKey] = nextMode
        });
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
        Settings.TextSizePercentText = $"{Math.Round(scale * 100):0}%";
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [UiZoomSettingKey] = scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    public async Task RefreshHeaderAsync(bool syncShortcuts = false)
    {
        var name = await _settings.GetAsync(SettingsKeys.ClinicName, "MedLedger Clinic");
        ClinicName = string.IsNullOrWhiteSpace(name) ? "MedLedger Clinic" : name;

        var logoRel = await _settings.GetAsync(SettingsKeys.ClinicLogoPath, "");
        var logoBadge = await _settings.GetAsync(SettingsKeys.ClinicLogoBadge, "TRANSPARENT");
        ClinicLogoBadgeBackground = ClinicIconHelper.NormalizeBadge(logoBadge) switch
        {
            "WHITE" => "#FFFFFF",
            "NAVY" => "#0F172A",
            _ => "#1E293B"
        };
        ClinicLogoBitmap?.Dispose();
        ClinicLogoBitmap = null;
        WindowIcon? nextIcon = null;
        string? customIcoPath = null;
        var icoRegenerated = false;
        var abs = _paths.ResolveExistingPath(logoRel);
        if (abs is not null)
        {
            try
            {
                using var s1 = File.OpenRead(abs);
                ClinicLogoBitmap = new Bitmap(s1);

                var (icoPath, regenerated) = ClinicIconHelper.EnsureVersionedIcon(_paths, abs, logoBadge);
                icoRegenerated = regenerated;
                if (!string.IsNullOrWhiteSpace(icoPath) && File.Exists(icoPath))
                {
                    customIcoPath = icoPath;
                    nextIcon = ClinicIconHelper.LoadWindowIconFromIco(icoPath);
                }

                nextIcon ??= ClinicIconHelper.CreateWindowIcon(abs, logoBadge);
            }
            catch { }
        }
        AppWindowIcon = nextIcon ?? ClinicIconHelper.LoadDefaultWindowIcon();
        // Always self-heal Start Menu, Desktop, and pinned Taskbar shortcuts in the background
        // (no-op when IconLocation already matches; skipped entirely in DEBUG builds).
        if (syncShortcuts || icoRegenerated || !string.IsNullOrWhiteSpace(customIcoPath))
        {
            var targetIco = customIcoPath;
            _ = Task.Run(() => ClinicIconHelper.SyncWindowsShortcutIcons(targetIco));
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
        OnPropertyChanged(nameof(ActiveSectionLabel));
        OnPropertyChanged(nameof(IsDashboardActive));
        OnPropertyChanged(nameof(IsAppointmentsActive));
        OnPropertyChanged(nameof(IsPatientsActive));
        OnPropertyChanged(nameof(IsInventoryActive));
        OnPropertyChanged(nameof(IsSuppliersActive));
        OnPropertyChanged(nameof(IsTreatmentsActive));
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
        if (ReferenceEquals(CurrentView, Consultation) && section != "Consultation")
            await Consultation.FlushPendingDraftAsync();

        if (ReferenceEquals(CurrentView, Settings) && section != "Settings")
            await Settings.FlushPendingSaveAsync();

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
            case "Suppliers":
                CurrentView = Suppliers;
                await Suppliers.LoadAsync();
                break;
            case "Treatments":
                CurrentView = Treatments;
                await Treatments.LoadAsync();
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

    public async Task OpenConsultationAsync(Guid appointmentId, int initialTabIndex = 0)
    {
        ActiveSection = "Consultation";
        CurrentView = Consultation;
        await Consultation.OpenAppointmentAsync(appointmentId, initialTabIndex);
    }

    public async Task OpenMedicineInInventoryAsync(Guid medicineId)
    {
        Inventory.StatusFilter = "ALL";
        await NavigateAsync("Inventory");
        var match = Inventory.Medicines.FirstOrDefault(m => m.Id == medicineId);
        if (match is not null)
        {
            Inventory.SelectedMedicine = match;
            await Inventory.OpenRestockAsync();
        }
    }

    public async Task OpenInventoryFilterAsync(string statusFilter)
    {
        Inventory.StatusFilter = statusFilter;
        await NavigateAsync("Inventory");
    }
}
