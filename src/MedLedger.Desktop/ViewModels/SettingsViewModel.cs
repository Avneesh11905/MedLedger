using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record ClinicTreatmentItem(string Name, decimal Fee)
{
    public override string ToString() => Name == "None" ? "None" : $"{Name} ({Fee:N2})";
}

public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly IOutboxService _outbox;
    private readonly IBackupService _backup;
    private readonly IAppPaths _paths;
    private readonly IFileDialogService _dialogs;
    private readonly AppUpdateService _updates;

    // Clinic Profile & Doctor
    [ObservableProperty] private string _clinicName = "";
    [ObservableProperty] private string _clinicAddress = "";
    [ObservableProperty] private string _clinicPhone = "";
    [ObservableProperty] private string _clinicRegNo = "";
    [ObservableProperty] private string _clinicLogoPath = "";
    [ObservableProperty] private string _clinicLogoBadge = "TRANSPARENT";
    [ObservableProperty] private Bitmap? _clinicLogoPreview;
    public string[] LogoBadgeOptions { get; } = ClinicIconHelper.BadgeOptions;
    public string ClinicLogoBadgeBackground => ClinicIconHelper.BadgeBackgroundHex(ClinicLogoBadge);
    partial void OnClinicLogoBadgeChanged(string value) => OnPropertyChanged(nameof(ClinicLogoBadgeBackground));
    [ObservableProperty] private string _doctorName = "";
    [ObservableProperty] private string _doctorQualification = "";
    [ObservableProperty] private string _doctorRegNo = "";
    [ObservableProperty] private string _doctorPhone = "";
    [ObservableProperty] private string _currencyCode = "INR";
    [ObservableProperty] private string _defaultDuration = "15";
    [ObservableProperty] private decimal _defaultConsultationFee;

    // Treatments catalog editor
    [ObservableProperty] private string _newTreatmentName = "";
    [ObservableProperty] private decimal _newTreatmentFee;
    public ObservableCollection<ClinicTreatmentItem> Treatments { get; } = [];
    public bool HasClinicLogo => ClinicLogoPreview != null;

    // Email & WhatsApp
    [ObservableProperty] private string _emailProviderMode = "MOCK_LOG";
    [ObservableProperty] private string _smtpHost = "smtp.resend.com";
    [ObservableProperty] private string _smtpPort = "465";
    [ObservableProperty] private bool _smtpSecure = true;
    [ObservableProperty] private string _smtpUsername = "resend";
    [ObservableProperty] private string _smtpPassword = "";
    [ObservableProperty] private string _smtpFromName = "MedLedger Clinic";
    [ObservableProperty] private string _smtpFromAddress = "";
    [ObservableProperty] private string _smtpReplyTo = "";
    [ObservableProperty] private string _testEmailTo = "";

    [ObservableProperty] private string _waProviderMode = "WA_ME_LINK";
    [ObservableProperty] private string _waPhoneNumberId = "";
    [ObservableProperty] private string _waAccessToken = "";
    [ObservableProperty] private string _waApiVersion = "v21.0";
    [ObservableProperty] private string _waTemplateBooked = "";
    [ObservableProperty] private string _waTemplateConfirmed = "";
    [ObservableProperty] private string _waTemplateRescheduled = "";
    [ObservableProperty] private string _waTemplateCancelled = "";
    [ObservableProperty] private string _waTemplateReminder = "";
    [ObservableProperty] private string _waTemplateReportPdf = "";
    [ObservableProperty] private string _testWaTo = "+91";

    // Backup
    [ObservableProperty] private string _backupPath = "";
    [ObservableProperty] private string _restorePath = "";
    [ObservableProperty] private string _lastBackupText = "Never";
    [ObservableProperty] private string _dataFolderPath = "";

    // Updates
    [ObservableProperty] private string _appVersionText = "";
    [ObservableProperty] private string _updateStatusText = "";
    [ObservableProperty] private string _updateGitHubToken = "";
    [ObservableProperty] private bool _isUpdateBusy;
    [ObservableProperty] private bool _isUpdateReadyToRestart;

    public string[] EmailModes { get; } = ["MOCK_LOG", "SMTP", "DISABLED"];
    public string[] WaModes { get; } = ["WA_ME_LINK", "META_CLOUD_API", "MOCK_LOG", "DISABLED"];
    public ObservableCollection<NotificationOutbox> OutboxItems { get; } = [];

    public event Func<Task>? SettingsChanged;

    public SettingsViewModel(ISettingsService settings, IOutboxService outbox, IBackupService backup, IAppPaths paths, IFileDialogService dialogs, AppUpdateService updates)
    {
        _settings = settings;
        _outbox = outbox;
        _backup = backup;
        _paths = paths;
        _dialogs = dialogs;
        _updates = updates;
        DataFolderPath = paths.RootDirectory;
        BackupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"MedLedger_Backup_{DateTime.Now:yyyyMMdd_HHmm}.zip");

        ApplyUpdateState(updates.CurrentState);
        _updates.StateChanged += state => Dispatcher.UIThread.Post(() => ApplyUpdateState(state));
    }

    private void ApplyUpdateState(UpdateState state)
    {
        AppVersionText = $"v{state.CurrentVersion}";
        UpdateStatusText = state.StatusText;
        IsUpdateBusy = state.IsCheckingOrDownloading;
        IsUpdateReadyToRestart = state.IsReadyToRestart;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var all = await _settings.GetAllAsync();
        string Get(string k, string def = "") => all.TryGetValue(k, out var v) ? v : def;

        ClinicName = Get(SettingsKeys.ClinicName, "MedLedger Clinic");
        ClinicAddress = Get(SettingsKeys.ClinicAddress);
        ClinicPhone = Get(SettingsKeys.ClinicPhone);
        ClinicRegNo = Get(SettingsKeys.ClinicRegNo);
        ClinicLogoPath = Get(SettingsKeys.ClinicLogoPath);
        ClinicLogoBadge = ClinicIconHelper.NormalizeBadge(Get(SettingsKeys.ClinicLogoBadge, "TRANSPARENT"));
        LoadLogoPreview();
        DoctorName = Get(SettingsKeys.DoctorName);
        DoctorQualification = Get(SettingsKeys.DoctorQualification);
        DoctorRegNo = Get(SettingsKeys.DoctorRegNo);
        DoctorPhone = Get(SettingsKeys.DoctorPhone);
        CurrencyCode = Get(SettingsKeys.CurrencyCode, "INR");
        DefaultDuration = Get(SettingsKeys.DefaultAppointmentDuration, "15");
        DefaultConsultationFee = decimal.TryParse(Get(SettingsKeys.DefaultConsultationFee, "0"), out var dcf) ? dcf : 0m;

        Treatments.Clear();
        var rawTreatments = Get(SettingsKeys.TreatmentsCatalogJson, "");
        if (!string.IsNullOrWhiteSpace(rawTreatments))
        {
            try
            {
                var items = JsonSerializer.Deserialize<List<ClinicTreatmentItem>>(rawTreatments);
                if (items != null)
                {
                    foreach (var t in items) Treatments.Add(t);
                }
            }
            catch { }
        }

        EmailProviderMode = Get(SettingsKeys.EmailProviderMode, "MOCK_LOG");
        SmtpHost = Get(SettingsKeys.SmtpHost, "smtp.resend.com");
        SmtpPort = Get(SettingsKeys.SmtpPort, "465");
        SmtpSecure = !string.Equals(Get(SettingsKeys.SmtpSecure, "true"), "false", StringComparison.OrdinalIgnoreCase);
        SmtpUsername = Get(SettingsKeys.SmtpUsername, "resend");
        SmtpPassword = Get(SettingsKeys.SmtpPassword);
        SmtpFromName = Get(SettingsKeys.SmtpFromName, "MedLedger Clinic");
        SmtpFromAddress = Get(SettingsKeys.SmtpFromAddress);
        SmtpReplyTo = Get(SettingsKeys.SmtpReplyTo);

        WaProviderMode = Get(SettingsKeys.WaProviderMode, "WA_ME_LINK");
        WaPhoneNumberId = Get(SettingsKeys.WaPhoneNumberId);
        WaAccessToken = Get(SettingsKeys.WaAccessToken);
        WaApiVersion = Get(SettingsKeys.WaApiVersion, "v21.0");
        WaTemplateBooked = Get(SettingsKeys.WaTemplateBooked);
        WaTemplateConfirmed = Get(SettingsKeys.WaTemplateConfirmed);
        WaTemplateRescheduled = Get(SettingsKeys.WaTemplateRescheduled);
        WaTemplateCancelled = Get(SettingsKeys.WaTemplateCancelled);
        WaTemplateReminder = Get(SettingsKeys.WaTemplateReminder);
        WaTemplateReportPdf = Get(SettingsKeys.WaTemplateReportPdf);

        var last = Get(SettingsKeys.LastBackupAt);
        LastBackupText = string.IsNullOrWhiteSpace(last) ? "Never" : last;

        UpdateGitHubToken = Get(SettingsKeys.UpdateGitHubToken);
        ApplyUpdateState(_updates.CurrentState);

        await LoadOutboxAsync();
    }

    [RelayCommand]
    public async Task LoadOutboxAsync()
    {
        OutboxItems.Clear();
        var page = await _outbox.GetOutboxAsync(null, null, 1, 100);
        foreach (var item in page.Items) OutboxItems.Add(item);
    }

    private void LoadLogoPreview()
    {
        ClinicLogoPreview?.Dispose();
        ClinicLogoPreview = null;

        var abs = _paths.ResolveExistingPath(ClinicLogoPath);
        if (abs is not null)
        {
            try
            {
                using var stream = File.OpenRead(abs);
                ClinicLogoPreview = new Bitmap(stream);
            }
            catch { }
        }
        OnPropertyChanged(nameof(HasClinicLogo));
    }

    [RelayCommand]
    public async Task UploadClinicLogoAsync()
    {
        var src = await ClinicIconHelper.PickLogoFileAsync(_dialogs);
        if (string.IsNullOrWhiteSpace(src) || !File.Exists(src)) return;

        ClinicLogoPath = ClinicIconHelper.SaveClinicLogo(src, _paths, ClinicLogoBadge);
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.ClinicLogoPath] = ClinicLogoPath,
            [SettingsKeys.ClinicLogoBadge] = ClinicIconHelper.NormalizeBadge(ClinicLogoBadge)
        });
        LoadLogoPreview();
        SetInfo("Clinic logo uploaded & taskbar shortcut icon synced.");
        if (SettingsChanged != null) await SettingsChanged();
    }

    [RelayCommand]
    public async Task RemoveClinicLogoAsync()
    {
        ClinicLogoPath = "";
        ClinicIconHelper.RemoveClinicLogo(_paths);
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.ClinicLogoPath] = ""
        });
        LoadLogoPreview();
        SetInfo("Clinic logo removed (reverted to default icon).");
        if (SettingsChanged != null) await SettingsChanged();
    }

    [RelayCommand]
    public async Task AddTreatmentAsync()
    {
        if (string.IsNullOrWhiteSpace(NewTreatmentName)) return;
        var added = new ClinicTreatmentItem(NewTreatmentName.Trim(), Math.Max(0, NewTreatmentFee));
        Treatments.Add(added);
        NewTreatmentName = "";
        NewTreatmentFee = 0;
        await SaveTreatmentsAsync($"Added & saved treatment: {added.Name}.");
    }

    [RelayCommand]
    public async Task RemoveTreatmentAsync(ClinicTreatmentItem item)
    {
        Treatments.Remove(item);
        await SaveTreatmentsAsync($"Removed & saved treatment: {item.Name}.");
    }

    private async Task SaveTreatmentsAsync(string statusMessage)
    {
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.TreatmentsCatalogJson] = JsonSerializer.Serialize(Treatments.ToList())
        });
        SetInfo(statusMessage);
    }

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.ClinicName] = ClinicName.Trim(),
            [SettingsKeys.ClinicAddress] = ClinicAddress.Trim(),
            [SettingsKeys.ClinicPhone] = ClinicPhone.Trim(),
            [SettingsKeys.ClinicRegNo] = ClinicRegNo.Trim(),
            [SettingsKeys.ClinicLogoBadge] = ClinicIconHelper.NormalizeBadge(ClinicLogoBadge),
            [SettingsKeys.DoctorName] = DoctorName.Trim(),
            [SettingsKeys.DoctorQualification] = DoctorQualification.Trim(),
            [SettingsKeys.DoctorRegNo] = DoctorRegNo.Trim(),
            [SettingsKeys.DoctorPhone] = DoctorPhone.Trim(),
            [SettingsKeys.CurrencyCode] = string.IsNullOrWhiteSpace(CurrencyCode) ? "INR" : CurrencyCode.Trim().ToUpperInvariant(),
            [SettingsKeys.DefaultAppointmentDuration] = string.IsNullOrWhiteSpace(DefaultDuration) ? "15" : DefaultDuration.Trim(),
            [SettingsKeys.DefaultConsultationFee] = DefaultConsultationFee.ToString("0.00"),
            [SettingsKeys.TreatmentsCatalogJson] = JsonSerializer.Serialize(Treatments.ToList()),

            [SettingsKeys.EmailProviderMode] = EmailProviderMode,
            [SettingsKeys.SmtpHost] = SmtpHost.Trim(),
            [SettingsKeys.SmtpPort] = SmtpPort.Trim(),
            [SettingsKeys.SmtpSecure] = SmtpSecure ? "true" : "false",
            [SettingsKeys.SmtpUsername] = SmtpUsername.Trim(),
            [SettingsKeys.SmtpPassword] = SmtpPassword,
            [SettingsKeys.SmtpFromName] = SmtpFromName.Trim(),
            [SettingsKeys.SmtpFromAddress] = SmtpFromAddress.Trim(),
            [SettingsKeys.SmtpReplyTo] = SmtpReplyTo.Trim(),

            [SettingsKeys.WaProviderMode] = WaProviderMode,
            [SettingsKeys.WaPhoneNumberId] = WaPhoneNumberId.Trim(),
            [SettingsKeys.WaAccessToken] = WaAccessToken,
            [SettingsKeys.WaApiVersion] = WaApiVersion.Trim(),
            [SettingsKeys.WaTemplateBooked] = WaTemplateBooked.Trim(),
            [SettingsKeys.WaTemplateConfirmed] = WaTemplateConfirmed.Trim(),
            [SettingsKeys.WaTemplateRescheduled] = WaTemplateRescheduled.Trim(),
            [SettingsKeys.WaTemplateCancelled] = WaTemplateCancelled.Trim(),
            [SettingsKeys.WaTemplateReminder] = WaTemplateReminder.Trim(),
            [SettingsKeys.WaTemplateReportPdf] = WaTemplateReportPdf.Trim(),

            [SettingsKeys.UpdateGitHubToken] = UpdateGitHubToken.Trim()
        });

        SetInfo("Settings saved (secrets encrypted via OS protector).");
        if (SettingsChanged != null) await SettingsChanged();
    }

    [RelayCommand]
    public async Task SendTestEmailAsync()
    {
        if (string.IsNullOrWhiteSpace(TestEmailTo)) { SetError("Enter a test email address."); return; }
        var res = await _settings.SendTestEmailAsync(TestEmailTo.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Test email sent ({EmailProviderMode}).");
    }

    [RelayCommand]
    public async Task SendTestWhatsAppAsync()
    {
        if (string.IsNullOrWhiteSpace(TestWaTo)) { SetError("Enter a test phone number in E.164 format."); return; }
        var res = await _settings.SendTestWhatsAppAsync(TestWaTo.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        if (!string.IsNullOrWhiteSpace(res.Value)) DesktopShell.OpenUrlOrFile(res.Value);
        SetInfo($"Test WhatsApp dispatched ({WaProviderMode}).");
    }

    [RelayCommand]
    public async Task RetryOutboxItemAsync(NotificationOutbox item)
    {
        var res = await _outbox.RetryOutboxAsync(item.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Retried outbox item {item.TemplateCode}.");
        await LoadOutboxAsync();
    }

    [RelayCommand]
    public async Task BrowseBackupFolderAsync()
    {
        var folder = await _dialogs.PickFolderAsync("Choose Backup Folder");
        if (!string.IsNullOrWhiteSpace(folder))
            BackupPath = Path.Combine(folder, $"MedLedger_Backup_{DateTime.Now:yyyyMMdd_HHmm}.zip");
    }

    [RelayCommand]
    public async Task BrowseBackupSaveFileAsync()
    {
        var file = await _dialogs.PickSaveFileAsync("Save Backup Archive", $"MedLedger_Backup_{DateTime.Now:yyyyMMdd_HHmm}.zip", "zip", "ZIP Archives", "*.zip");
        if (!string.IsNullOrWhiteSpace(file)) BackupPath = file;
    }

    [RelayCommand]
    public async Task BrowseRestoreFileAsync()
    {
        var file = await _dialogs.PickOpenFileAsync("Select Backup Archive to Restore", "ZIP Archives", "*.zip");
        if (!string.IsNullOrWhiteSpace(file)) RestorePath = file;
    }

    [RelayCommand]
    public async Task CreateBackupAsync()
    {
        if (string.IsNullOrWhiteSpace(BackupPath)) { SetError("Specify a destination .zip path."); return; }
        var res = await _backup.CreateBackupZipAsync(BackupPath.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Backup created at {res.Value}");
        await LoadAsync();
        if (SettingsChanged != null) await SettingsChanged();
    }

    [RelayCommand]
    public async Task RestoreBackupAsync()
    {
        if (string.IsNullOrWhiteSpace(RestorePath)) { SetError("Specify a .zip backup path to restore."); return; }
        var ok = await ConfirmAsync(
            "Restore Backup?",
            $"Replace current data with '{Path.GetFileName(RestorePath.Trim())}'? A safety backup of your current database will be created first.",
            confirmLabel: "Restore Backup",
            cancelLabel: "Cancel");
        if (!ok) return;
        var res = await _backup.RestoreBackupZipAsync(RestorePath.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo("Backup restored! Please restart MedLedger to reload fresh data.");
    }

    [RelayCommand]
    public void OpenDataFolder() => DesktopShell.OpenUrlOrFile(_paths.RootDirectory);

    [RelayCommand]
    public void OpenLogsFolder() => DesktopShell.OpenUrlOrFile(_paths.LogsDirectory);

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        await _updates.CheckAndDownloadAsync(silent: false);
    }

    [RelayCommand]
    public void ApplyUpdateAndRestart() => _updates.ApplyAndRestart();

    [RelayCommand]
    public async Task SaveUpdateTokenAsync()
    {
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.UpdateGitHubToken] = UpdateGitHubToken.Trim()
        });
        SetInfo("GitHub update token saved (encrypted via OS protector).");
    }
}
