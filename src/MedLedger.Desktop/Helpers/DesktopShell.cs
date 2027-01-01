using System.Diagnostics;
using MedLedger.Core.Contracts;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.Helpers;

public static class DesktopShell
{
    public static void OpenUrlOrFile(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        });
    }

    public static async Task<bool> IsSmtpConfiguredAsync(ISettingsService settings, CancellationToken ct = default)
    {
        var all = await settings.GetAllAsync(ct);
        var mode = all.GetValueOrDefault(SettingsKeys.EmailProviderMode, "").Trim().ToUpperInvariant();
        if (mode != "SMTP") return false;

        var host = all.GetValueOrDefault(SettingsKeys.SmtpHost, "");
        var from = all.GetValueOrDefault(SettingsKeys.SmtpFromAddress, "");
        var user = all.GetValueOrDefault(SettingsKeys.SmtpUsername, "");
        var pass = all.GetValueOrDefault(SettingsKeys.SmtpPassword, "");
        return !string.IsNullOrWhiteSpace(host)
            && !string.IsNullOrWhiteSpace(from)
            && (string.IsNullOrWhiteSpace(user) || !string.IsNullOrWhiteSpace(pass));
    }
}
