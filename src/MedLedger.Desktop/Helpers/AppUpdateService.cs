using System.Reflection;
using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace MedLedger.Desktop.Helpers;

public sealed record UpdateState(
    string CurrentVersion,
    string StatusText,
    bool IsCheckingOrDownloading,
    bool IsUpdateAvailable,
    bool IsReadyToRestart);

public sealed class AppUpdateService(ISettingsService settings, ILogger<AppUpdateService> logger)
{
    public const string GitHubRepoUrl = "https://github.com/Avneesh11905/MedLedger";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);

    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;
    private bool _isBusy;

    public event Action<UpdateState>? StateChanged;

    public string CurrentVersion { get; } = ReadAssemblyVersion();

    public UpdateState CurrentState { get; private set; } = new(
        CurrentVersion: ReadAssemblyVersion(),
        StatusText: "Ready to check for updates.",
        IsCheckingOrDownloading: false,
        IsUpdateAvailable: false,
        IsReadyToRestart: false);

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
                    CurrentVersion: CurrentVersion,
                    StatusText: "Dev build detected — auto-updates activate when installed via Setup.exe.",
                    IsCheckingOrDownloading: false,
                    IsUpdateAvailable: false,
                    IsReadyToRestart: false));
                return;
            }

            var installedVersion = _manager.CurrentVersion?.ToString() ?? CurrentVersion;
            Publish(new UpdateState(installedVersion, "Checking GitHub Releases...", true, false, false));

            var update = await _manager.CheckForUpdatesAsync().WaitAsync(CheckTimeout, ct);
            if (update is null)
            {
                _pendingUpdate = null;
                Publish(new UpdateState(installedVersion, $"You're up to date (v{installedVersion}).", false, false, false));
                return;
            }

            _pendingUpdate = update;
            var targetVer = update.TargetFullRelease.Version.ToString();
            Publish(new UpdateState(installedVersion, "Downloading", true, true, false));

            await _manager.DownloadUpdatesAsync(update);

            Publish(new UpdateState(installedVersion, "Restart to update", false, true, true));
            logger.LogInformation("Velopack update v{Version} downloaded and ready to apply.", targetVer);
        }
        catch (TimeoutException)
        {
            logger.LogWarning("Update check timed out after {Seconds}s.", CheckTimeout.TotalSeconds);
            Publish(new UpdateState(
                CurrentVersion: _manager?.CurrentVersion?.ToString() ?? CurrentVersion,
                StatusText: "Couldn't reach the update server in time. Check your internet connection and click Check for Updates to try again.",
                IsCheckingOrDownloading: false,
                IsUpdateAvailable: false,
                IsReadyToRestart: false));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Update check failed.");
            var status = ex is HttpRequestException h && h.StatusCode == System.Net.HttpStatusCode.NotFound
                ? "Couldn't reach the update server. If the repository is private, check your access token under Advanced."
                : ex is HttpRequestException h2 && h2.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                    ? "The access token was rejected. Please check it under Advanced settings."
                    : silent
                        ? "Automatic update check failed. Click Check for Updates to retry."
                        : FriendlyErrors.Describe(ex, "checking for updates");

            Publish(new UpdateState(
                CurrentVersion: _manager?.CurrentVersion?.ToString() ?? CurrentVersion,
                StatusText: status,
                IsCheckingOrDownloading: false,
                IsUpdateAvailable: false,
                IsReadyToRestart: false));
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
