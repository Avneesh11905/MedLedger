using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class SetupWizardDialogViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly IFileDialogService _dialogs;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _clinicName = "";
    [ObservableProperty] private string _doctorName = "";
    [ObservableProperty] private decimal _defaultConsultationFee;
    [ObservableProperty] private Bitmap? _logoPreview;
    [ObservableProperty] private string _logoBadge = "NAVY";
    [ObservableProperty] private string? _pendingLogoSourcePath;
    [ObservableProperty] private string? _inlineError;

    public string[] LogoBadgeOptions { get; } = ClinicIconHelper.BadgeOptions;
    public string LogoBadgeBackground => ClinicIconHelper.BadgeBackgroundHex(LogoBadge);
    partial void OnLogoBadgeChanged(string value) => OnPropertyChanged(nameof(LogoBadgeBackground));
    public bool HasLogoPreview => LogoPreview != null;

    public event Func<Task>? Completed;

    public SetupWizardDialogViewModel(ISettingsService settings, IAppPaths paths, IFileDialogService dialogs)
    {
        _settings = settings;
        _paths = paths;
        _dialogs = dialogs;
    }

    public void Open(string clinicName = "", string doctorName = "", decimal defaultConsultationFee = 0m)
    {
        InlineError = null;
        ClinicName = clinicName;
        DoctorName = doctorName;
        DefaultConsultationFee = defaultConsultationFee;
        PendingLogoSourcePath = null;
        SetPreview(null);
        IsOpen = true;
    }

    [RelayCommand]
    public async Task PickLogoAsync()
    {
        var src = await ClinicIconHelper.PickLogoFileAsync(_dialogs);
        if (string.IsNullOrWhiteSpace(src) || !File.Exists(src)) return;

        try
        {
            using var fs = File.OpenRead(src);
            SetPreview(new Bitmap(fs));
            PendingLogoSourcePath = src;
            InlineError = null;
        }
        catch
        {
            InlineError = "Could not load that image file. Please select a valid PNG, JPG, or WebP.";
        }
    }

    [RelayCommand]
    public void RemoveLogo()
    {
        PendingLogoSourcePath = null;
        SetPreview(null);
    }

    [RelayCommand]
    public async Task SaveAndStartAsync()
    {
        InlineError = null;
        if (string.IsNullOrWhiteSpace(ClinicName))
        {
            InlineError = "Please enter your clinic name.";
            return;
        }

        try
        {
            var updates = new Dictionary<string, string>
            {
                [SettingsKeys.ClinicName] = ClinicName.Trim(),
                [SettingsKeys.DoctorName] = DoctorName.Trim(),
                [SettingsKeys.DefaultConsultationFee] = Math.Max(0, DefaultConsultationFee).ToString("0.00"),
                [SettingsKeys.ClinicLogoBadge] = ClinicIconHelper.NormalizeBadge(LogoBadge),
                [SettingsKeys.OnboardingCompleted] = "true"
            };

            if (!string.IsNullOrWhiteSpace(PendingLogoSourcePath) && File.Exists(PendingLogoSourcePath))
                updates[SettingsKeys.ClinicLogoPath] = ClinicIconHelper.SaveClinicLogo(PendingLogoSourcePath, _paths, LogoBadge);

            await _settings.SaveAsync(updates);
            SetPreview(null);
            IsOpen = false;
            SetInfo($"Welcome to {ClinicName.Trim()}! You can update branding anytime in Settings.");
            if (Completed != null) await Completed();
        }
        catch (Exception ex)
        {
            InlineError = MedLedger.Desktop.Helpers.FriendlyErrors.DescribeAndLog(ex, "saving clinic setup");
        }
    }

    [RelayCommand]
    public async Task SkipAsync()
    {
        await _settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.OnboardingCompleted] = "true"
        });
        SetPreview(null);
        IsOpen = false;
    }

    private void SetPreview(Bitmap? next)
    {
        LogoPreview?.Dispose();
        LogoPreview = next;
        OnPropertyChanged(nameof(HasLogoPreview));
    }
}
