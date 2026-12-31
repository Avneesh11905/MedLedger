using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.Desktop.ViewModels;
using MedLedger.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace MedLedger.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = Program.Services.GetService<IAppPaths>();
            Dispatcher.UIThread.UnhandledException += (_, e) =>
                CrashRecovery.HandleUiException(e, desktop.MainWindow, paths);

            var vm = Program.Services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = new MainWindow { DataContext = vm };
            _ = vm.InitializeAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
