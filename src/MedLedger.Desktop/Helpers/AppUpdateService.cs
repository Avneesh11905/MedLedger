using System.Reflection;
using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace MedLedger.Desktop.Helpers;

public sealed record UpdateState(
    bool IsInstalled,
    string CurrentVersion,
    string StatusText,
    bool IsCheckingOrDownloading,
    bool IsUpdateAvailable,
    bool IsReadyToRestart,
    string? TargetVersion);

public sealed class AppUpdateService(ISettingsService settings, ILogger<AppUpdateService> logger)
{
    public const string GitHubRepoUrl = "https://github.com/Avneesh11905/MedLedger";

    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;
    private bool _isBusy;

    public event Action<UpdateState>? StateChanged;

    public string CurrentVersion { get; } = ReadAssemblyVersion();

    public UpdateState CurrentState { get; private set; } = new(
        IsInstalled: false,
        CurrentVersion: ReadAssemblyVersion(),
        StatusText: "Ready to check for updates.",
        IsCheckingOrDownloading: false,
        IsUpdateAvailable: false,
        IsReadyToRestart: false,
        TargetVersion: null);

    public async Task CheckAndDownloadAsync(bool silent = false, CancellationToken ct = default)
    {
        if (_isBusy) return;
        _isBusy = true;

        try
        {
            var token = await settings.GetAsync(SettingsKeys.UpdateGitHubToken, "", ct);
            var source = new GithubSource(GitHubRepoUrl, string.IsNullOrWhiteSpace(token) ? null : token.Trim(), prerelease: false);
            _manager = new UpdateManager(source);

            if (!_manager.IsInstalled)
            {
                Publish(new UpdateState(
                    IsInstalled: false,
                    CurrentVersion: CurrentVersion,
                    StatusText: "Dev build detected — auto-updates activate when installed via Setup.exe.",
                    IsCheckingOrDownloading: false,
                    IsUpdateAvailable: false,
                    IsReadyToRestart: false,
                    TargetVersion: null));
                return;
            }

            var installedVersion = _manager.CurrentVersion?.ToString() ?? CurrentVersion;
            Publish(new UpdateState(true, installedVersion, "Checking GitHub Releases...", true, false, false, null));

            var update = await _manager.CheckForUpdatesAsync();
            if (update is null)
            {
                _pendingUpdate = null;
                Publish(new UpdateState(true, installedVersion, $"You're up to date (v{installedVersion}).", false, false, false, null));
                return;
            }

            _pendingUpdate = update;
            var targetVer = update.TargetFullRelease.Version.ToString();
            Publish(new UpdateState(true, installedVersion, $"Downloading update v{targetVer} (0%)...", true, true, false, targetVer));

            await _manager.DownloadUpdatesAsync(update, progress =>
            {
                Publish(new UpdateState(true, installedVersion, $"Downloading update v{targetVer} ({progress}%)...", true, true, false, targetVer));
            });

            Publish(new UpdateState(true, installedVersion, $"Update v{targetVer} is ready. Restart to install.", false, true, true, targetVer));
            logger.LogInformation("Velopack update v{Version} downloaded and ready to apply.", targetVer);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Update check failed.");
            var status = ex is HttpRequestException h && h.StatusCode == System.Net.HttpStatusCode.NotFound
                ? "Could not reach GitHub Releases (404). If the repository is private, save a read-only GitHub token below."
                : ex is HttpRequestException h2 && h2.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                    ? "GitHub rejected the access token (check Contents: Read permission)."
                    : silent
                        ? "Automatic update check failed. Click Check for Updates to retry."
                        : $"Update check failed: {ex.Message}";

            Publish(new UpdateState(
                IsInstalled: _manager?.IsInstalled ?? false,
                CurrentVersion: _manager?.CurrentVersion?.ToString() ?? CurrentVersion,
                StatusText: status,
                IsCheckingOrDownloading: false,
                IsUpdateAvailable: false,
                IsReadyToRestart: false,
                TargetVersion: null));
        }
        finally
        {
            _isBusy = false;
        }
    }

    public void ApplyAndRestart()
    {
        if (_manager is null || _pendingUpdate is null)
            return;
        _manager.ApplyUpdatesAndRestart(_pendingUpdate);
    }

    private void Publish(UpdateState state)
    {
        CurrentState = state;
        StateChanged?.Invoke(state);
    }

    private static string ReadAssemblyVersion()
    {
        var ver = Assembly.GetEntryAssembly()?.GetName().Version;
        return ver is null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
    }
}
