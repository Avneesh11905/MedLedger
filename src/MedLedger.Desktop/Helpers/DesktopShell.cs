using System.Diagnostics;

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
}
