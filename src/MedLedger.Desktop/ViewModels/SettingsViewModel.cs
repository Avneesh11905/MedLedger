using System.Collections.ObjectModel;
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

public sealed record SettingOption(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record OutboxRowVm(
    NotificationOutbox Item,
    string ChannelLabel,
    string TemplateLabel,
    string Recipient,
    string Status,
    string StatusLabel,
    string? ErrorSummary)
{
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorSummary);
    public bool CanRetry => Status is "FAILED" or "DEAD_LETTER" or "PENDING";
}

public sealed record BackupRowVm(string FullPath, string DisplayDate, string FileName, string SizeText);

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
    [ObservableProperty] private decimal _followUpConsultationFee;
    [ObservableProperty] private int _followUpWindowDays = 7;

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
    [ObservableProperty] private string _autoBackupFolder = "";
    [ObservableProperty] private string _lastBackupText = "Never";
    [ObservableProperty] private string _dataFolderPath = "";

    // Email presets & auto-save tracking
    [ObservableProperty] private string _selectedEmailPreset = "Custom";
    [ObservableProperty] private string _emailPresetHint = "";
    [ObservableProperty] private bool _hasUnsavedChanges;
    [ObservableProperty] private string _autoSaveStatus = "Auto-save on";
    private string? _savedSnapshot;
    private string? _savedHeaderSnapshot;
    private bool _suppressSnapshot;
    private bool _hasPendingAutoSave;
    private CancellationTokenSource? _autoSaveCts;
    private readonly SemaphoreSlim _autoSaveGate = new(1, 1);

    internal TimeSpan AutoSaveDebounce { get; set; } = TimeSpan.FromMilliseconds(600);
    internal bool HasPendingAutoSave => _hasPendingAutoSave;

    // Updates
    [ObservableProperty] private string _appVersionText = "";
    [ObservableProperty] private string _updateStatusText = "";
    [ObservableProperty] private string _updateGitHubToken = "";
    [ObservableProperty] private bool _isUpdateBusy;
    [ObservableProperty] private bool _isUpdateReadyToRestart;
    [ObservableProperty] private string _textSizePercentText = "100%";

    public event Func<double, Task>? TextSizeDeltaRequested;
    public event Func<Task>? TextSizeResetRequested;

    [RelayCommand]
    public async Task DecreaseTextSizeAsync()
    {
        if (TextSizeDeltaRequested != null) await TextSizeDeltaRequested(-MainWindowViewModel.ZoomStep);
    }

    [RelayCommand]
    public async Task IncreaseTextSizeAsync()
    {
        if (TextSizeDeltaRequested != null) await TextSizeDeltaRequested(MainWindowViewModel.ZoomStep);
    }

    [RelayCommand]
    public async Task ResetTextSizeAsync()
    {
        if (TextSizeResetRequested != null) await TextSizeResetRequested();
    }

    public SettingOption[] EmailModes { get; } =
    [
        new("MOCK_LOG", "Test mode (save to log only)"),
        new("SMTP", "Send via Email Server"),
        new("DISABLED", "Disabled")
    ];
    public SettingOption[] WaModes { get; } =
    [
        new("WA_ME_LINK", "Open WhatsApp on this PC"),
        new("META_CLOUD_API", "WhatsApp Business API (automatic)"),
        new("MOCK_LOG", "Test mode (save to log only)"),
        new("DISABLED", "Disabled")
    ];
    public SettingOption[] CurrencyOptions { get; } =
    [
        new("INR", "INR (₹)"),
        new("USD", "USD ($)"),
        new("EUR", "EUR (€)"),
        new("GBP", "GBP (£)"),
        new("AED", "AED (د.إ)"),
        new("SGD", "SGD (S$)")
    ];

    public SettingOption SelectedEmailMode
    {
        get => EmailModes.FirstOrDefault(o => string.Equals(o.Value, EmailProviderMode, StringComparison.OrdinalIgnoreCase)) ?? EmailModes[0];
        set { if (value is not null && EmailProviderMode != value.Value) EmailProviderMode = value.Value; }
    }
    public SettingOption SelectedWaMode
    {
        get => WaModes.FirstOrDefault(o => string.Equals(o.Value, WaProviderMode, StringComparison.OrdinalIgnoreCase)) ?? WaModes[0];
        set { if (value is not null && WaProviderMode != value.Value) WaProviderMode = value.Value; }
    }
    public SettingOption SelectedCurrencyOption
    {
        get => CurrencyOptions.FirstOrDefault(o => string.Equals(o.Value, CurrencyCode, StringComparison.OrdinalIgnoreCase)) ?? CurrencyOptions[0];
        set { if (value is not null && CurrencyCode != value.Value) CurrencyCode = value.Value; }
    }

    public bool ShowSmtpFields => string.Equals(EmailProviderMode, "SMTP", StringComparison.OrdinalIgnoreCase);
    public bool ShowWaMetaFields => string.Equals(WaProviderMode, "META_CLOUD_API", StringComparison.OrdinalIgnoreCase);

    partial void OnEmailProviderModeChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedEmailMode));
        OnPropertyChanged(nameof(ShowSmtpFields));
    }
    partial void OnWaProviderModeChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedWaMode));
        OnPropertyChanged(nameof(ShowWaMetaFields));
    }
    partial void OnCurrencyCodeChanged(string value) => OnPropertyChanged(nameof(SelectedCurrencyOption));

    public string[] EmailPresets { get; } = ["Custom", "Gmail", "Outlook / Microsoft 365", "Resend"];

    public ObservableCollection<BackupRowVm> RecentBackups { get; } = [];
    public ObservableCollection<OutboxRowVm> OutboxItems { get; } = [];

    partial void OnSelectedEmailPresetChanged(string value)
    {
        if (_suppressSnapshot) return;
        switch (value)
        {
            case "Gmail":
                SmtpHost = "smtp.gmail.com";
                SmtpPort = "465";
                SmtpSecure = true;
                EmailPresetHint = "For Gmail, turn on 2-Step Verification and paste a 16-character App Password below.";
                break;
            case "Outlook / Microsoft 365":
                SmtpHost = "smtp.office365.com";
                SmtpPort = "587";
                SmtpSecure = true;
                EmailPresetHint = "Use your full Outlook/Microsoft 365 email address as the username.";
                break;
            case "Resend":
                SmtpHost = "smtp.resend.com";
                SmtpPort = "465";
                SmtpSecure = true;
                SmtpUsername = "resend";
                EmailPresetHint = "Paste your Resend API key into the Password field.";
                break;
            default:
                EmailPresetHint = "";
                break;
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_suppressSnapshot || _savedSnapshot is null) return;
        if (e.PropertyName is nameof(HasUnsavedChanges) or nameof(AutoSaveStatus) or nameof(TextSizePercentText)
            or nameof(SelectedEmailPreset) or nameof(EmailPresetHint)
            or nameof(TestEmailTo) or nameof(TestWaTo) or nameof(BackupPath) or nameof(RestorePath)
            or nameof(AppVersionText) or nameof(UpdateStatusText) or nameof(IsUpdateBusy) or nameof(IsUpdateReadyToRestart)
            or nameof(LastBackupText) or nameof(DataFolderPath) or nameof(HasClinicLogo) or nameof(ClinicLogoPreview)
            or nameof(ClinicLogoBadgeBackground) or nameof(SelectedEmailMode) or nameof(SelectedWaMode)
            or nameof(SelectedCurrencyOption) or nameof(ShowSmtpFields) or nameof(ShowWaMetaFields))
        {
            return;
        }
        var dirty = BuildSnapshot() != _savedSnapshot;
        HasUnsavedChanges = dirty;
        if (dirty)
            ScheduleAutoSave();
    }

    private string BuildHeaderSnapshot() => string.Join("\u001F", ClinicName.Trim(), ClinicIconHelper.NormalizeBadge(ClinicLogoBadge));

    private string BuildSnapshot() => string.Join("\u001F",
        ClinicName, ClinicAddress, ClinicPhone, ClinicRegNo, ClinicLogoBadge,
        DoctorName, DoctorQualification, DoctorRegNo, DoctorPhone,
        CurrencyCode, DefaultDuration, DefaultConsultationFee.ToString("0.00"),
        FollowUpConsultationFee.ToString("0.00"), FollowUpWindowDays.ToString(),
        EmailProviderMode, SmtpHost, SmtpPort, SmtpSecure, SmtpUsername, SmtpPassword,
        SmtpFromName, SmtpFromAddress, SmtpReplyTo,
        WaProviderMode, WaPhoneNumberId, WaAccessToken, WaApiVersion,
        WaTemplateBooked, WaTemplateConfirmed, WaTemplateRescheduled,
        WaTemplateCancelled, WaTemplateReminder, WaTemplateReportPdf,
        AutoBackupFolder, UpdateGitHubToken);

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

        _suppressSnapshot = true;
        try
        {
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
        var rawFuFee = Get(SettingsKeys.FollowUpConsultationFee, "");
        FollowUpConsultationFee = decimal.TryParse(rawFuFee, out var fuf) ? fuf : DefaultConsultationFee;
        FollowUpWindowDays = int.TryParse(Get(SettingsKeys.FollowUpWindowDays, "7"), out var fuw) ? Math.Max(0, fuw) : 7;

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
        LastBackupText = string.IsNullOrWhiteSpace(last) ? "Never" : (DateTimeOffset.TryParse(last, out var ldt) ? ldt.ToLocalTime().ToString("dd MMM yyyy, hh:mm tt") : last);
        AutoBackupFolder = Get(SettingsKeys.AutoBackupFolder);
        RefreshRecentBackups();

        SelectedEmailPreset = SmtpHost.Trim().ToLowerInvariant() switch
        {
            "smtp.gmail.com" => "Gmail",
            "smtp.office365.com" => "Outlook / Microsoft 365",
            "smtp.resend.com" => "Resend",
            _ => "Custom"
        };
        EmailPresetHint = "";

        UpdateGitHubToken = Get(SettingsKeys.UpdateGitHubToken);
        ApplyUpdateState(_updates.CurrentState);
        }
        finally
        {
            _suppressSnapshot = false;
        }

        await LoadOutboxAsync();

        _savedSnapshot = BuildSnapshot();
        _savedHeaderSnapshot = BuildHeaderSnapshot();
        HasUnsavedChanges = false;
        _hasPendingAutoSave = false;
        CancelPendingTimer();
        AutoSaveStatus = "Auto-save on";
    }

    private void RefreshRecentBackups()
    {
        RecentBackups.Clear();
        var today = DateTime.Today;
        foreach (var b in _backup.ListRecentBackups(AutoBackupFolder))
        {
            var day = b.CreatedLocal.Date;
            var dateLabel = day == today
                ? $"Today, {b.CreatedLocal:hh:mm tt}"
                : day == today.AddDays(-1)
                    ? $"Yesterday, {b.CreatedLocal:hh:mm tt}"
                    : b.CreatedLocal.ToString("dd MMM yyyy, hh:mm tt");
            var sizeText = b.SizeBytes >= 1024 * 1024
                ? $"{b.SizeBytes / (1024.0 * 1024.0):0.0} MB"
                : $"{Math.Max(1, b.SizeBytes / 1024)} KB";
            RecentBackups.Add(new BackupRowVm(b.FullPath, dateLabel, b.FileName, sizeText));
        }
    }

    [RelayCommand]
    public async Task LoadOutboxAsync()
    {
        OutboxItems.Clear();
        var page = await _outbox.GetOutboxAsync(null, null, 1, 100);
        foreach (var item in page.Items)
        {
            var channel = item.Channel.ToUpperInvariant() switch
            {
                "EMAIL" => "Email",
                "WHATSAPP" => "WhatsApp",
                _ => item.Channel
            };
            var template = item.TemplateCode.ToUpperInvariant() switch
            {
                "APPT_BOOKED" => "Appointment Booked",
                "APPT_CONFIRMED" => "Appointment Confirmed",
                "APPT_RESCHEDULED" => "Appointment Rescheduled",
                "APPT_CANCELLED" => "Appointment Cancelled",
                "APPT_REMINDER" => "Appointment Reminder",
                "REPORT_PDF" => "Visit Report PDF",
                "ANALYTICS_REPORT" => "Analytics Summary",
                _ => item.TemplateCode.Replace('_', ' ')
            };
            var statusLabel = item.Status.ToUpperInvariant() switch
            {
                "LINK_READY" => "Ready to Send",
                "MOCK_SENT" => "Test Sent",
                "SENT_MANUAL" => "Sent",
                "SENT" => "Sent",
                "PENDING" => "Pending",
                "DEAD_LETTER" => "Failed",
                "FAILED" => "Retrying",
                _ => item.Status.Replace('_', ' ')
            };
            OutboxItems.Add(new OutboxRowVm(
                item,
                channel,
                template,
                string.IsNullOrWhiteSpace(item.RecipientAddress) ? "—" : item.RecipientAddress,
                item.Status,
                statusLabel,
                string.IsNullOrWhiteSpace(item.LastError) ? null : item.LastError.Trim()));
        }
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
        SetInfo("Clinic logo updated.");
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
        SetInfo("Clinic logo removed.");
        if (SettingsChanged != null) await SettingsChanged();
    }

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        CancelPendingTimer();
        await PersistSettingsAsync(notifyToast: true, forceRefreshHeader: true);
    }

    public async Task FlushPendingSaveAsync()
    {
        CancelPendingTimer();
        if (!HasUnsavedChanges && !_hasPendingAutoSave)
            return;
        await PersistSettingsAsync(notifyToast: false, forceRefreshHeader: false);
    }

    private void CancelPendingTimer()
    {
        var old = Interlocked.Exchange(ref _autoSaveCts, null);
        if (old is not null)
        {
            old.Cancel();
            old.Dispose();
        }
    }

    private void ScheduleAutoSave()
    {
        _hasPendingAutoSave = true;
        AutoSaveStatus = "Unsaved…";
        var cts = new CancellationTokenSource();
        var old = Interlocked.Exchange(ref _autoSaveCts, cts);
        if (old is not null)
        {
            old.Cancel();
            old.Dispose();
        }
        _ = RunDebouncedSaveAsync(cts.Token);
    }

    private async Task RunDebouncedSaveAsync(CancellationToken ct)
    {
        try
        {
            if (AutoSaveDebounce > TimeSpan.Zero)
                await Task.Delay(AutoSaveDebounce, ct);
            if (ct.IsCancellationRequested) return;
            await PersistSettingsAsync(notifyToast: false, forceRefreshHeader: false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer change or explicit flush.
        }
    }

    private async Task PersistSettingsAsync(bool notifyToast, bool forceRefreshHeader)
    {
        await _autoSaveGate.WaitAsync();
        try
        {
            var snapshotBeingSaved = BuildSnapshot();
            var headerSnapshotBeingSaved = BuildHeaderSnapshot();
            var headerChanged = forceRefreshHeader || headerSnapshotBeingSaved != _savedHeaderSnapshot;

            AutoSaveStatus = "Saving…";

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
                [SettingsKeys.FollowUpConsultationFee] = FollowUpConsultationFee.ToString("0.00"),
                [SettingsKeys.FollowUpWindowDays] = Math.Max(0, FollowUpWindowDays).ToString(),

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

                [SettingsKeys.AutoBackupFolder] = AutoBackupFolder.Trim(),
                [SettingsKeys.UpdateGitHubToken] = UpdateGitHubToken.Trim()
            });

            _savedSnapshot = snapshotBeingSaved;
            _savedHeaderSnapshot = headerSnapshotBeingSaved;

            var stillDirty = BuildSnapshot() != _savedSnapshot;
            HasUnsavedChanges = stillDirty;
            _hasPendingAutoSave = stillDirty;
            AutoSaveStatus = stillDirty ? "Unsaved…" : $"Saved {DateTime.Now:hh:mm tt}";

            if (notifyToast)
                SetInfo("Settings saved.");

            if (headerChanged && SettingsChanged != null)
                await SettingsChanged();
        }
        catch (Exception ex)
        {
            AutoSaveStatus = "Auto-save failed";
            SetError(FriendlyErrors.DescribeAndLog(ex, "saving settings", _paths.LogsDirectory));
        }
        finally
        {
            _autoSaveGate.Release();
        }
    }

    [RelayCommand]
    public async Task SendTestEmailAsync()
    {
        if (string.IsNullOrWhiteSpace(TestEmailTo)) { SetError("Enter a test email address."); return; }
        var res = await _settings.SendTestEmailAsync(TestEmailTo.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo("Test email sent.");
    }

    [RelayCommand]
    public async Task SendTestWhatsAppAsync()
    {
        var cc = PhoneHelper.InferCountryCode(ClinicPhone);
        var normalized = PhoneHelper.Normalize(TestWaTo, cc);
        if (string.IsNullOrWhiteSpace(normalized)) { SetError("Enter a phone number (10 digits or with country code, e.g. +919876543210)."); return; }
        TestWaTo = normalized;
        var res = await _settings.SendTestWhatsAppAsync(normalized);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        if (!string.IsNullOrWhiteSpace(res.Value)) DesktopShell.OpenUrlOrFile(res.Value);
        SetInfo("Test WhatsApp message sent.");
    }

    [RelayCommand]
    public async Task RetryOutboxItemAsync(OutboxRowVm row)
    {
        var res = await _outbox.RetryOutboxAsync(row.Item.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo($"Retried {row.TemplateLabel}.");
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
    public async Task BrowseAutoBackupFolderAsync()
    {
        var folder = await _dialogs.PickFolderAsync("Choose Auto-Backup Folder (e.g., OneDrive or Google Drive)");
        if (string.IsNullOrWhiteSpace(folder)) return;
        AutoBackupFolder = folder;
        await _settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.AutoBackupFolder] = folder });
        _savedSnapshot = BuildSnapshot();
        HasUnsavedChanges = false;
        RefreshRecentBackups();
        SetInfo("Auto-backup folder saved. Daily backups will also be copied here.");
    }

    [RelayCommand]
    public async Task ClearAutoBackupFolderAsync()
    {
        AutoBackupFolder = "";
        await _settings.SaveAsync(new Dictionary<string, string> { [SettingsKeys.AutoBackupFolder] = "" });
        _savedSnapshot = BuildSnapshot();
        HasUnsavedChanges = false;
        RefreshRecentBackups();
        SetInfo("Custom auto-backup folder cleared.");
    }

    [RelayCommand]
    public async Task RestoreBackupEntryAsync(BackupRowVm entry)
    {
        var ok = await ConfirmAsync(
            "Restore Backup?",
            $"Replace current clinic data with the backup from {entry.DisplayDate}? A safety backup of your current data will be saved first.",
            confirmLabel: "Restore Backup",
            cancelLabel: "Cancel");
        if (!ok) return;
        var res = await _backup.RestoreBackupZipAsync(entry.FullPath);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        SetInfo("Backup restored! Please restart MedLedger to reload fresh data.");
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
    public async Task ExportSupportBundleAsync()
    {
        var defaultName = $"MedLedger_Support_{DateTime.Now:yyyyMMdd_HHmm}.zip";
        var dest = await _dialogs.PickSaveFileAsync("Export Support Bundle", defaultName, "zip", "ZIP Archives", "*.zip");
        if (string.IsNullOrWhiteSpace(dest)) return;

        try
        {
            await SupportBundle.ExportBundleAsync(_paths, dest);
            SetInfo($"Support bundle saved to {Path.GetFileName(dest)} (no patient data included).");
        }
        catch (Exception ex)
        {
            SetError(FriendlyErrors.DescribeAndLog(ex, "exporting the support bundle", _paths.LogsDirectory));
        }
    }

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
        SetInfo("Access token saved.");
    }
}
