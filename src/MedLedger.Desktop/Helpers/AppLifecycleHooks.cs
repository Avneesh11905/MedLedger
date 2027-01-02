using System.Diagnostics;
using System.Text;
using Velopack;

namespace MedLedger.Desktop.Helpers;

public static class AppLifecycleHooks
{
    /// <summary>
    /// Runs Velopack install/update/uninstall lifecycle hooks. Must execute before app startup.
    /// </summary>
    public static void Run()
    {
        var velopackApp = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            velopackApp
                .OnAfterUpdateFastCallback(_ => ClinicIconHelper.SyncFromCachedMetaIfAvailable())
                .OnBeforeUninstallFastCallback(_ => LaunchUninstallDataPrompt());
        }
        velopackApp.Run();
    }

    /// <summary>
    /// Spawns a detached native Windows confirmation dialog asking whether to delete
    /// %APPDATA%\MedLedger (patient DB, PDFs, logo, logs, backups). Running detached avoids
    /// Velopack's 30-second uninstall hook timeout and defaults to "No" to protect clinic data.
    /// </summary>
    private static void LaunchUninstallDataPrompt()
    {
        try
        {
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MedLedger");
            if (!Directory.Exists(dataDir))
                return;

            const string psScript = """
                Add-Type -AssemblyName System.Windows.Forms
                $dir = $env:MEDLEDGER_DATA_DIR
                if (-not $dir -or -not (Test-Path -LiteralPath $dir)) { exit 0 }
                $msg = "MedLedger is being uninstalled.`n`nDo you also want to permanently delete ALL clinic data (patient database, prescriptions, PDF reports, clinic logo, logs, and local backups)?`n`nFolder: $dir`n`nChoose 'No' if you plan to reinstall later or want to keep your records."
                $ans = [System.Windows.Forms.MessageBox]::Show(
                    $msg,
                    "MedLedger — Delete Clinic Data?",
                    [System.Windows.Forms.MessageBoxButtons]::YesNo,
                    [System.Windows.Forms.MessageBoxIcon]::Warning,
                    [System.Windows.Forms.MessageBoxDefaultButton]::Button2)
                if ($ans -eq [System.Windows.Forms.DialogResult]::Yes) {
                    try { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction Stop }
                    catch {
                        [System.Windows.Forms.MessageBox]::Show(
                            "Some files could not be deleted (they may still be open):`n$($_.Exception.Message)",
                            "MedLedger",
                            [System.Windows.Forms.MessageBoxButtons]::OK,
                            [System.Windows.Forms.MessageBoxIcon]::Warning) | Out-Null
                    }
                }
                """;

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["MEDLEDGER_DATA_DIR"] = dataDir;
            Process.Start(psi);
        }
        catch { }
    }
}
