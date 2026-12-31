using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MedLedger.Desktop.Helpers;

public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;

    private SingleInstanceGuard(Mutex mutex) => _mutex = mutex;

    public static SingleInstanceGuard? TryAcquire()
    {
#if DEBUG
        const string name = @"Local\MedLedger_Desktop_SingleInstance_Dev";
#else
        const string name = @"Local\MedLedger_Desktop_SingleInstance_Prod";
#endif
        var mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        if (createdNew)
            return new SingleInstanceGuard(mutex);

        mutex.Dispose();
        TryFocusExistingWindow();
        return null;
    }

    public void Dispose()
    {
        try { _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
    }

    private static void TryFocusExistingWindow()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var current = Process.GetCurrentProcess();
            var other = Process.GetProcessesByName(current.ProcessName)
                .FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != nint.Zero);
            if (other is null)
                return;

            ShowWindow(other.MainWindowHandle, SwRestore);
            SetForegroundWindow(other.MainWindowHandle);
        }
        catch { }
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}
