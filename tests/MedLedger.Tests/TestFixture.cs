using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Notifications;
using MedLedger.Infrastructure.Pdf;
using MedLedger.Infrastructure.Persistence;
using MedLedger.Infrastructure.Security;
using MedLedger.Infrastructure.Services;
using MedLedger.SharedKernel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedLedger.Tests;

internal sealed class TempAppPaths : IAppPaths, IDisposable
{
    public string RootDirectory { get; }
    public string DataDirectory => Path.Combine(RootDirectory, "data");
    public string DatabasePath => Path.Combine(DataDirectory, "medledger.db");
    public string ReportsDirectory => Path.Combine(RootDirectory, "reports");
    public string AssetsDirectory => Path.Combine(RootDirectory, "assets");
    public string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public TempAppPaths()
    {
        RootDirectory = Path.Combine(Path.GetTempPath(), "MedLedgerTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ReportsDirectory);
        Directory.CreateDirectory(AssetsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public string ResolveRelative(string relativePath)
        => Path.GetFullPath(Path.Combine(RootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public void Dispose()
    {
        using (var conn = new SqliteConnection($"Data Source={DatabasePath}"))
            SqliteConnection.ClearPool(conn);
        try { if (Directory.Exists(RootDirectory)) Directory.Delete(RootDirectory, recursive: true); } catch { }
    }
}

internal sealed class TestFixture : IDisposable
{
    public TempAppPaths Paths { get; } = new();
    public MedLedgerDbContext Db { get; }
    public ISettingsService Settings { get; }
    public IPatientService Patients { get; }
    public IAppointmentService Appointments { get; }
    public IInventoryService Inventory { get; }
    public ISupplierService Suppliers { get; }
    public ITreatmentService Treatments { get; }
    public IConsultationService Consultations { get; }
    public IReportPdfService Reports { get; }
    public IOutboxService Outbox { get; }
    public IAnalyticsService Analytics { get; }
    public IBackupService Backup { get; }

    public TestFixture()
    {
        var opts = new DbContextOptionsBuilder<MedLedgerDbContext>()
            .UseSqlite($"Data Source={Paths.DatabasePath}")
            .Options;
        Db = new MedLedgerDbContext(opts);
        Db.Database.EnsureCreated();
        Db.InitializeSqlitePragmasAsync().GetAwaiter().GetResult();

        var protector = new OsSecretProtector();
        Settings = new SettingsService(Db, protector, NullLogger<SettingsService>.Instance);
        Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.ClinicName] = "Test Clinic",
            [SettingsKeys.DoctorName] = "Dr. Test",
            [SettingsKeys.CurrencyCode] = "INR",
            [SettingsKeys.EmailProviderMode] = "MOCK_LOG",
            [SettingsKeys.WaProviderMode] = "WA_ME_LINK"
        }).GetAwaiter().GetResult();

        var factory = new NotificationAdapterFactory(Settings, NullLoggerFactory.Instance);
        Outbox = new OutboxService(Db, factory, Paths, NullLogger<OutboxService>.Instance);
        Patients = new PatientService(Db);
        Appointments = new AppointmentService(Db, factory, Settings);
        Inventory = new InventoryService(Db);
        Suppliers = new SupplierService(Db);
        Treatments = new TreatmentService(Db);
        Consultations = new ConsultationService(Db, Settings);
        Reports = new ReportPdfService(Db, Settings, new QuestPdfGenerator(), Paths, Outbox);
        Analytics = new AnalyticsService(Db, Settings, new QuestPdfGenerator(), Paths, Outbox);
        Backup = new BackupService(Db, Paths, Settings, NullLogger<BackupService>.Instance);
    }

    public void Dispose()
    {
        Db.Dispose();
        Paths.Dispose();
    }
}
