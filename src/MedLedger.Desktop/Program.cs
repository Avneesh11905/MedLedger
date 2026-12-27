using Avalonia;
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

        Services = new ServiceCollection()
            .RegisterServices()
            .BuildServiceProvider();

        AppBootstrap.InitializeDatabaseAsync(Services).GetAwaiter().GetResult();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
