using Avalonia;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace MedLedger.Desktop;

internal static class Program
{
    public static ServiceProvider Services { get; private set; } = null!;

    [STAThread]
    public static void Main(string[] args)
    {
        // Must execute first so Velopack handles install/update/uninstall hooks cleanly.
        AppLifecycleHooks.Run();

        using var singleInstance = SingleInstanceGuard.TryAcquire();
        if (singleInstance is null)
            return;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                SupportBundle.WriteCrashLog(ex, "APPDOMAIN");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            SupportBundle.WriteCrashLog(e.Exception, "TASK");
            e.SetObserved();
        };

        try
        {
            Services = new ServiceCollection()
                .RegisterServices()
                .BuildServiceProvider();

            AppBootstrap.InitializeDatabaseAsync(Services).GetAwaiter().GetResult();

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            IAppPaths? paths = null;
            try { paths = Services?.GetService<IAppPaths>(); } catch { }
            CrashRecovery.HandleFatalStartup(ex, paths);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
