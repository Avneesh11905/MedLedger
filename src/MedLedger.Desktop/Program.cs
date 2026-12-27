using Avalonia;
using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Desktop.Helpers;
using MedLedger.Desktop.ViewModels;
using MedLedger.Infrastructure.Logging;
using MedLedger.Infrastructure.Notifications;
using MedLedger.Infrastructure.Pdf;
using MedLedger.Infrastructure.Persistence;
using MedLedger.Infrastructure.Security;
using MedLedger.Infrastructure.Services;
using MedLedger.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Velopack;

namespace MedLedger.Desktop;

internal static class Program
{
    public static ServiceProvider Services { get; private set; } = null!;

    [STAThread]
    public static void Main(string[] args)
    {
        // Must execute first so Velopack handles install/update/uninstall hooks cleanly.
        VelopackApp.Build().Run();

        var appPaths = new AppPaths();
        var services = new ServiceCollection();

        services.AddSingleton<IAppPaths>(appPaths);
        services.AddSingleton<ISecretProtector, OsSecretProtector>();
        services.AddSingleton<IPdfGenerator, QuestPdfGenerator>();

        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddProvider(new RollingFileLoggerProvider(appPaths.LogsDirectory));
        });

        services.AddDbContextFactory<MedLedgerDbContext>(options =>
            options.UseSqlite($"Data Source={appPaths.DatabasePath}"));

        services.AddTransient<MedLedgerDbContext>(sp =>
            sp.GetRequiredService<IDbContextFactory<MedLedgerDbContext>>().CreateDbContext());

        services.AddSingleton<IFileDialogService, AvaloniaFileDialogService>();
        services.AddSingleton<AppUpdateService>();
        services.AddSingleton<INotificationAdapterFactory, NotificationAdapterFactory>();
        services.AddTransient<ISettingsService, SettingsService>();
        services.AddTransient<IOutboxService, OutboxService>();
        services.AddTransient<IPatientService, PatientService>();
        services.AddTransient<IAppointmentService, AppointmentService>();
        services.AddTransient<IInventoryService, InventoryService>();
        services.AddTransient<IConsultationService, ConsultationService>();
        services.AddTransient<IReportPdfService, ReportPdfService>();
        services.AddTransient<IAnalyticsService, AnalyticsService>();
        services.AddTransient<IBackupService, BackupService>();

        services.AddTransient<DashboardViewModel>();
        services.AddTransient<PatientsViewModel>();
        services.AddTransient<AppointmentsViewModel>();
        services.AddTransient<ConsultationViewModel>();
        services.AddTransient<InventoryViewModel>();
        services.AddTransient<AnalyticsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();

        Services = services.BuildServiceProvider();

        InitializeDatabaseAsync().GetAwaiter().GetResult();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static async Task InitializeDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var paths = scope.ServiceProvider.GetRequiredService<IAppPaths>();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<MedLedgerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        await db.MigrateWithBackupAsync(paths.DatabasePath, backupDir);

        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        try
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IOutboxService>();
            var processed = await outbox.ProcessPendingAsync();
            if (processed > 0)
                logger.LogInformation("Processed {Count} pending outbox items on startup", processed);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Startup outbox retry pass failed; will retry on next outbound trigger");
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
