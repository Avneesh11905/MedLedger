using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MedLedger.Desktop.Helpers;

public static class AppBootstrap
{
    public static async Task InitializeDatabaseAsync(ServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var paths = scope.ServiceProvider.GetRequiredService<IAppPaths>();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<MedLedgerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        await db.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
    }

    public static async Task RunDeferredMaintenanceAsync(ServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        try
        {
            var backup = scope.ServiceProvider.GetRequiredService<IBackupService>();
            var autoRes = await backup.RunDailyAutoBackupAsync();
            if (autoRes.IsSuccess && !string.IsNullOrWhiteSpace(autoRes.Value))
                logger.LogInformation("Created daily automatic backup: {File}", Path.GetFileName(autoRes.Value));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Daily auto-backup failed on startup");
        }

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
}
