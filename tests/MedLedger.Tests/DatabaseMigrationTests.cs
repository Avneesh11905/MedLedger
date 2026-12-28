using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Tests;

public class DatabaseMigrationTests
{
    private static MedLedgerDbContext CreateContext(string dbPath)
    {
        var opts = new DbContextOptionsBuilder<MedLedgerDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        return new MedLedgerDbContext(opts);
    }

    [Fact]
    public async Task MigrateWithBackup_Creates_Fresh_Database_And_History()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");

        await using (var db = CreateContext(paths.DatabasePath))
        {
            await db.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Contains("20261227180323_InitialCreate", applied);
            Assert.Contains("20261227214752_AddStockPurchasePayments", applied);
            Assert.Contains("20261227224044_AddSuppliersTable", applied);
        }

        Assert.True(File.Exists(paths.DatabasePath));
        Assert.False(Directory.Exists(backupDir));
    }

    [Fact]
    public async Task MigrateWithBackup_Baselines_Legacy_EnsureCreated_Db_Preserving_Data()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");

        // Simulate an already-installed PC created with EnsureCreatedAsync() (no __EFMigrationsHistory)
        await using (var legacy = CreateContext(paths.DatabasePath))
        {
            await legacy.Database.EnsureCreatedAsync();
            legacy.Patients.Add(new Patient
            {
                Id = Guid.NewGuid(),
                PatientCode = "PAT-000001",
                FullName = "Existing Clinic Patient",
                Sex = "FEMALE",
                PhoneE164 = "+919876543210",
                PreferredChannel = "NONE",
                IsActive = true,
                CreatedAt = "2026-01-01T00:00:00Z",
                UpdatedAt = "2026-01-01T00:00:00Z"
            });
            await legacy.SaveChangesAsync();
        }

        // First launch on updated app: must NOT throw "table already exists", must back up and preserve data
        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            Assert.Empty(await upgraded.Database.GetPendingMigrationsAsync());
            var patient = await upgraded.Patients.AsNoTracking().SingleAsync();
            Assert.Equal("Existing Clinic Patient", patient.FullName);
        }

        var backups = Directory.GetFiles(backupDir, "pre-baseline-*.db");
        Assert.Single(backups);

        // Second launch is a clean no-op (no duplicate backup created)
        await using (var restart = CreateContext(paths.DatabasePath))
        {
            await restart.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
        }
        Assert.Single(Directory.GetFiles(backupDir, "pre-baseline-*.db"));
    }

    [Fact]
    public async Task MigrateWithBackup_Adds_Missing_TreatmentsColumn_On_Legacy_Db()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");

        await using (var legacy = CreateContext(paths.DatabasePath))
        {
            await legacy.Database.EnsureCreatedAsync();
            await legacy.Database.ExecuteSqlRawAsync("ALTER TABLE consultations DROP COLUMN treatments_json;");
        }

        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);

            await using var conn = new SqliteConnection($"Data Source={paths.DatabasePath}");
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA table_info(consultations);";
            await using var reader = await cmd.ExecuteReaderAsync();
            var hasTreatments = false;
            while (await reader.ReadAsync())
            {
                if (reader.GetString(1) == "treatments_json")
                    hasTreatments = true;
            }
            Assert.True(hasTreatments);
        }
    }
}
