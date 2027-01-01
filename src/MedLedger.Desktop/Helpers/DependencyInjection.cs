using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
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

namespace MedLedger.Desktop.Helpers;

public static class DependencyInjection
{
    public static IServiceCollection RegisterServices(this IServiceCollection services)
    {
#if DEBUG
        var appPaths = new AppPaths(isDevelopment: true);
#else
        var appPaths = new AppPaths(isDevelopment: false);
#endif

        services.AddSingleton<IAppPaths>(appPaths);
        services.AddSingleton<ISecretProtector, OsSecretProtector>();
        services.AddSingleton<IPdfGenerator, QuestPdfGenerator>();

        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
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
        services.AddTransient<ISupplierService, SupplierService>();
        services.AddTransient<ITreatmentService, TreatmentService>();
        services.AddTransient<IConsultationService, ConsultationService>();
        services.AddTransient<IReportPdfService, ReportPdfService>();
        services.AddTransient<IAnalyticsService, AnalyticsService>();
        services.AddTransient<IBackupService, BackupService>();

        services.AddTransient<DashboardViewModel>();
        services.AddTransient<PatientsViewModel>();
        services.AddTransient<AppointmentsViewModel>();
        services.AddTransient<ConsultationViewModel>();
        services.AddTransient<InventoryViewModel>();
        services.AddTransient<SuppliersViewModel>();
        services.AddTransient<TreatmentsViewModel>();
        services.AddTransient<AnalyticsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();

        return services;
    }
}
