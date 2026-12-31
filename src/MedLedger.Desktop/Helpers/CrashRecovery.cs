using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MedLedger.Core.Ports;

namespace MedLedger.Desktop.Helpers;

public static class CrashRecovery
{
    private static bool _showingDialog;

    public static void HandleFatalStartup(Exception ex, IAppPaths? paths = null)
    {
        var logFile = SupportBundle.WriteCrashLog(ex, "STARTUP", paths?.LogsDirectory);
        var logsDir = paths?.LogsDirectory ?? SupportBundle.GetDefaultLogsDirectory();
        var friendly = FriendlyErrors.Describe(ex, "starting MedLedger");
        var details = $"{friendly}\n\nYour patient data is safe.";
        if (!string.IsNullOrWhiteSpace(logFile))
            details += $"\n\nDetails were saved to:\n{logFile}";

        ShowNativeAlert("MedLedger — Could Not Start", details + "\n\nOpen the Logs folder now?", logsDir);
    }

    public static void HandleUiException(DispatcherUnhandledExceptionEventArgs e, Window? owner, IAppPaths? paths)
    {
        SupportBundle.WriteCrashLog(e.Exception, "UI", paths?.LogsDirectory);
        e.Handled = true;

        if (_showingDialog)
            return;

        _showingDialog = true;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await ShowRecoveryWindowAsync(e.Exception, owner, paths);
            }
            catch
            {
                ShowNativeAlert(
                    "MedLedger — Unexpected Error",
                    "Something went wrong, but your patient data is safe.\n\nOpen the Logs folder now?",
                    paths?.LogsDirectory ?? SupportBundle.GetDefaultLogsDirectory());
            }
            finally
            {
                _showingDialog = false;
            }
        });
    }

    private static async Task ShowRecoveryWindowAsync(Exception ex, Window? owner, IAppPaths? paths)
    {
        var logsDir = paths?.LogsDirectory ?? SupportBundle.GetDefaultLogsDirectory();
        var summary = SupportBundle.BuildSummary(paths, ex);
        var friendly = FriendlyErrors.Describe(ex, "processing that action");

        var win = new Window
        {
            Title = "MedLedger — Something went wrong",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Background = Brushes.White
        };

        var copyBtn = new Button { Content = "Copy Support Info" };
        copyBtn.Classes.Add("secondary");
        copyBtn.Click += async (_, _) =>
        {
            try
            {
                var cb = TopLevel.GetTopLevel(win)?.Clipboard;
                if (cb is not null)
                {
                    await cb.SetTextAsync(summary);
                    copyBtn.Content = "Copied!";
                }
            }
            catch { }
        };

        var logsBtn = new Button { Content = "Open Logs" };
        logsBtn.Classes.Add("secondary");
        logsBtn.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(logsDir);
                DesktopShell.OpenUrlOrFile(logsDir);
            }
            catch { }
        };

        var restartBtn = new Button { Content = "Restart" };
        restartBtn.Classes.Add("secondary");
        restartBtn.Click += (_, _) =>
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            }
            catch { }
            Environment.Exit(0);
        };

        var continueBtn = new Button { Content = "Continue" };
        continueBtn.Classes.Add("primary");
        continueBtn.Click += (_, _) => win.Close();

        win.Content = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(22),
            Children =
            {
                new TextBlock
                {
                    Text = "Something went wrong",
                    FontSize = 18,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brush.Parse("#0F172A")
                },
                new TextBlock
                {
                    Text = "Don't worry — your patient data is safe. " + friendly,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                    Foreground = Brush.Parse("#334155")
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { copyBtn, logsBtn, restartBtn, continueBtn }
                }
            }
        };

        if (owner is not null && owner.IsVisible)
            await win.ShowDialog(owner);
        else
            win.Show();
    }

    private static void ShowNativeAlert(string title, string message, string logsDir)
    {
        Console.Error.WriteLine($"[{title}] {message}");
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var result = MessageBoxW(nint.Zero, message, title, MbYesNo | MbIconError);
            if (result == IdYes && Directory.Exists(logsDir))
                DesktopShell.OpenUrlOrFile(logsDir);
        }
        catch { }
    }

    private const uint MbYesNo = 0x00000004;
    private const uint MbIconError = 0x00000010;
    private const int IdYes = 6;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);
}
