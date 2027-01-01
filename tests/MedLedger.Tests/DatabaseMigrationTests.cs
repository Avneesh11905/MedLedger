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
            Assert.Contains("20261228004952_AddTreatmentsTables", applied);
            Assert.Contains("20270102020500_AddConsultationVisitType", applied);
            Assert.Contains("20270102021500_AddAppointmentVisitType", applied);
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

    [Fact]
    public async Task MigrateWithBackup_Backfills_Legacy_Treatments_Json_Into_Tables()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");

        await using (var legacy = CreateContext(paths.DatabasePath))
        {
            await legacy.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            legacy.ClinicSettings.Add(new ClinicSetting
            {
                Key = "treatments_catalog_json",
                ValueText = """[{"Name":"Abhyanga","Fee":750.5},{"Name":"ECG","Fee":300}]""",
                IsEncrypted = false,
                UpdatedAt = "2026-01-01T00:00:00Z"
            });
            var patientId = Guid.NewGuid();
            var apptId = Guid.NewGuid();
            legacy.Patients.Add(new Patient
            {
                Id = patientId, PatientCode = "PAT-000010", FullName = "Legacy Patient", Sex = "MALE",
                PhoneE164 = "+919900000001", PreferredChannel = "NONE", IsActive = true,
                CreatedAt = "2026-01-01T00:00:00Z", UpdatedAt = "2026-01-01T00:00:00Z"
            });
            legacy.Appointments.Add(new Appointment
            {
                Id = apptId, PatientId = patientId, ScheduledStartUtc = "2026-01-02T09:00:00Z",
                ScheduledEndUtc = "2026-01-02T09:15:00Z", Status = "CHECKED_IN",
                CreatedAt = "2026-01-01T00:00:00Z", UpdatedAt = "2026-01-01T00:00:00Z"
            });
            legacy.Consultations.Add(new Consultation
            {
                Id = Guid.NewGuid(), AppointmentId = apptId, PatientId = patientId, Status = "DRAFT",
                PaymentStatus = "UNPAID", TreatmentsJson = """[{"Name":"Abhyanga","Fee":750.5}]""",
                CreatedAt = "2026-01-02T09:00:00Z", UpdatedAt = "2026-01-02T09:00:00Z"
            });
            await legacy.SaveChangesAsync();
            await legacy.Database.ExecuteSqlRawAsync("DELETE FROM clinic_settings WHERE key = 'startup_data_repairs_version';");
        }

        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            var catalog = await upgraded.Treatments.AsNoTracking().OrderBy(t => t.Name).ToListAsync();
            Assert.Equal(2, catalog.Count);
            Assert.Equal("Abhyanga", catalog[0].Name);
            Assert.Equal(75050, catalog[0].FeeMinor);

            var linked = await upgraded.ConsultationTreatments.AsNoTracking().SingleAsync();
            Assert.Equal(catalog[0].Id, linked.TreatmentId);
            Assert.Equal("Abhyanga", linked.NameSnapshot);
            Assert.Equal(75050, linked.FeeSnapshotMinor);
        }
    }

    [Fact]
    public async Task MigrateWithBackup_Repairs_Legacy_Dotted_Utc_Timestamps()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        var apptId = Guid.NewGuid();
        var patientId = Guid.NewGuid();

        await using (var db = CreateContext(paths.DatabasePath))
        {
            await db.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO patients (id, patient_code, full_name, is_dob_estimated, sex, phone_e164, preferred_channel, email_opt_in, is_active, created_at, updated_at)
                VALUES ({patientId}, 'PAT-900001', 'Dot Date', 0, 'MALE', '+919999999999', 'NONE', 0, 1, '2026-12-28T12.04.16Z', '2026-12-28T12.04.16Z');
                """);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO appointments (id, patient_id, scheduled_start_utc, scheduled_end_utc, status, is_walk_in, version, created_at, updated_at)
                VALUES ({apptId}, {patientId}, '2026-12-28T12.04.16Z', '2026-12-28T12.19.16Z', 'SCHEDULED', 0, 1, '2026-12-28T12.04.16Z', '2026-12-28T12.04.16Z');
                """);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM clinic_settings WHERE key = 'startup_data_repairs_version';");
        }

        await using (var reopened = CreateContext(paths.DatabasePath))
        {
            await reopened.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            var patient = await reopened.Patients.AsNoTracking().SingleAsync(p => p.Id == patientId);
            var appt = await reopened.Appointments.AsNoTracking().SingleAsync(a => a.Id == apptId);
            Assert.Equal("2026-12-28T12:04:16Z", patient.CreatedAt);
            Assert.Equal("2026-12-28T12:04:16Z", patient.UpdatedAt);
            Assert.Equal("2026-12-28T12:04:16Z", appt.ScheduledStartUtc);
            Assert.Equal("2026-12-28T12:19:16Z", appt.ScheduledEndUtc);
        }
    }

    [Fact]
    public async Task MigrateWithBackup_Backfills_Suppliers_From_Orphan_Restock_Transactions()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        var medId = Guid.NewGuid();
        var tx1Id = Guid.NewGuid();
        var tx2Id = Guid.NewGuid();
        var tx3Id = Guid.NewGuid();

        await using (var db = CreateContext(paths.DatabasePath))
        {
            await db.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            db.Medicines.Add(new Medicine
            {
                Id = medId,
                Sku = "BF-001",
                GenericName = "Backfill Med",
                BaseUnit = "TABLET",
                CurrentQuantityMilli = 30_000,
                LowThresholdMilli = 10_000,
                CriticalThresholdMilli = 2_000,
                IsActive = true,
                CreatedAt = "2026-01-01T00:00:00Z",
                UpdatedAt = "2026-01-01T00:00:00Z"
            });
            db.StockTransactions.AddRange(
                new StockTransaction
                {
                    Id = tx1Id, MedicineId = medId, TxType = "RESTOCK_IN",
                    QuantityDeltaMilli = 10_000, BalanceAfterMilli = 10_000,
                    SupplierName = "Legacy Pharma", SupplierPhone = null,
                    CreatedAt = "2026-01-02T00:00:00Z"
                },
                new StockTransaction
                {
                    Id = tx2Id, MedicineId = medId, TxType = "RESTOCK_IN",
                    QuantityDeltaMilli = 10_000, BalanceAfterMilli = 20_000,
                    SupplierName = "legacy pharma", SupplierPhone = "+919800001122",
                    CreatedAt = "2026-01-03T00:00:00Z"
                },
                new StockTransaction
                {
                    Id = tx3Id, MedicineId = medId, TxType = "RESTOCK_IN",
                    QuantityDeltaMilli = 10_000, BalanceAfterMilli = 30_000,
                    SupplierName = "Second Supplier", SupplierPhone = "+919800003344",
                    CreatedAt = "2026-01-04T00:00:00Z"
                });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM clinic_settings WHERE key = 'startup_data_repairs_version';");
        }

        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            var suppliers = await upgraded.Suppliers.AsNoTracking().OrderBy(s => s.Name).ToListAsync();
            Assert.Equal(2, suppliers.Count);
            var legacy = suppliers.Single(s => string.Equals(s.Name, "Legacy Pharma", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("+919800001122", legacy.Phone);

            var txs = await upgraded.StockTransactions.AsNoTracking().ToDictionaryAsync(t => t.Id);
            Assert.Equal(legacy.Id, txs[tx1Id].SupplierId);
            Assert.Equal(legacy.Id, txs[tx2Id].SupplierId);
            Assert.Equal(suppliers.Single(s => s.Name == "Second Supplier").Id, txs[tx3Id].SupplierId);
        }
    }

    [Fact]
    public async Task MigrateWithBackup_Upgrades_To_AddConsultationVisitType_With_Existing_Rows()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        var patientId = Guid.NewGuid();
        var appt1Id = Guid.NewGuid();
        var appt2Id = Guid.NewGuid();
        var c1Id = Guid.NewGuid();
        var c2Id = Guid.NewGuid();

        // Create DB stopped at the migration right before AddConsultationVisitType
        await using (var pre = CreateContext(paths.DatabasePath))
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(pre.Database);
            await migrator.MigrateAsync("20261228004952_AddTreatmentsTables");

            await pre.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO patients (id, patient_code, full_name, is_dob_estimated, sex, phone_e164, preferred_channel, email_opt_in, is_active, created_at, updated_at)
                VALUES ({patientId}, 'PAT-000001', 'Episode Test', 0, 'MALE', '+919800001111', 'NONE', 0, 1, '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                INSERT INTO appointments (id, patient_id, scheduled_start_utc, scheduled_end_utc, status, version, is_walk_in, created_at, updated_at)
                VALUES ({appt1Id}, {patientId}, '2026-12-20T09:00:00Z', '2026-12-20T09:15:00Z', 'CHECKED_IN', 1, 1, '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                INSERT INTO consultations (id, appointment_id, patient_id, status, discount_amount, payment_status, currency_code, finalized_at, created_at, updated_at)
                VALUES ({c1Id}, {appt1Id}, {patientId}, 'FINALIZED', 0, 'UNPAID', 'INR', '2026-12-20T09:15:00Z', '2026-12-20T09:00:00Z', '2026-12-20T09:15:00Z');
                """);
        }

        // Upgrade via MigrateWithBackupAsync
        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            Assert.Empty(await upgraded.Database.GetPendingMigrationsAsync());

            var existing = await upgraded.Consultations.AsNoTracking().SingleAsync(c => c.Id == c1Id);
            Assert.Equal("FIRST_VISIT", existing.VisitType);
            Assert.Null(existing.FollowUpOfConsultationId);

            // Linked FOLLOW_UP row persists cleanly
            upgraded.Appointments.Add(new Appointment
            {
                Id = appt2Id, PatientId = patientId,
                ScheduledStartUtc = "2026-12-22T09:00:00Z", ScheduledEndUtc = "2026-12-22T09:15:00Z",
                Status = "CHECKED_IN", Version = 1, IsWalkIn = true,
                CreatedAt = "2026-12-22T09:00:00Z", UpdatedAt = "2026-12-22T09:00:00Z"
            });
            upgraded.Consultations.Add(new Consultation
            {
                Id = c2Id, AppointmentId = appt2Id, PatientId = patientId,
                Status = "FINALIZED", VisitType = "FOLLOW_UP", FollowUpOfConsultationId = c1Id,
                DiscountAmountMinor = 0, PaymentStatus = "UNPAID", CurrencyCode = "INR",
                FinalizedAt = "2026-12-22T09:15:00Z",
                CreatedAt = "2026-12-22T09:00:00Z", UpdatedAt = "2026-12-22T09:15:00Z"
            });
            await upgraded.SaveChangesAsync();
        }

        // Verify CHECK constraint and ON DELETE SET NULL directly in SQLite
        await using var conn = new SqliteConnection($"Data Source={paths.DatabasePath}");
        await conn.OpenAsync();
        await using (var fkOn = conn.CreateCommand())
        {
            fkOn.CommandText = "PRAGMA foreign_keys = ON;";
            await fkOn.ExecuteNonQueryAsync();
        }

        await using (var badCmd = conn.CreateCommand())
        {
            badCmd.CommandText = "UPDATE consultations SET visit_type = 'INVALID_TYPE' WHERE id = @id;";
            badCmd.Parameters.AddWithValue("@id", c2Id.ToString().ToUpperInvariant());
            await Assert.ThrowsAsync<SqliteException>(() => badCmd.ExecuteNonQueryAsync());
        }

        await using (var delCmd = conn.CreateCommand())
        {
            delCmd.CommandText = "DELETE FROM consultations WHERE id = @id;";
            delCmd.Parameters.AddWithValue("@id", c1Id.ToString().ToUpperInvariant());
            await delCmd.ExecuteNonQueryAsync();
        }

        await using (var checkCmd = conn.CreateCommand())
        {
            checkCmd.CommandText = "SELECT follow_up_of_consultation_id FROM consultations WHERE id = @id;";
            checkCmd.Parameters.AddWithValue("@id", c2Id.ToString().ToUpperInvariant());
            var val = await checkCmd.ExecuteScalarAsync();
            Assert.True(val is DBNull or null);
        }
    }

    [Fact]
    public async Task MigrateWithBackup_Upgrades_To_AddAppointmentVisitType_With_Existing_Rows()
    {
        using var paths = new TempAppPaths();
        var backupDir = Path.Combine(paths.RootDirectory, "backups");
        var patientId = Guid.NewGuid();
        var appt1Id = Guid.NewGuid();
        var appt2Id = Guid.NewGuid();
        var c1Id = Guid.NewGuid();

        await using (var pre = CreateContext(paths.DatabasePath))
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(pre.Database);
            await migrator.MigrateAsync("20270102020500_AddConsultationVisitType");

            await pre.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO patients (id, patient_code, full_name, is_dob_estimated, sex, phone_e164, preferred_channel, email_opt_in, is_active, created_at, updated_at)
                VALUES ({patientId}, 'PAT-000001', 'Appt Visit Type Test', 0, 'MALE', '+919800001122', 'NONE', 0, 1, '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                INSERT INTO appointments (id, patient_id, scheduled_start_utc, scheduled_end_utc, status, version, is_walk_in, created_at, updated_at)
                VALUES ({appt1Id}, {patientId}, '2026-12-20T09:00:00Z', '2026-12-20T09:15:00Z', 'CHECKED_IN', 1, 1, '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                INSERT INTO consultations (id, appointment_id, patient_id, status, visit_type, discount_amount, payment_status, currency_code, finalized_at, created_at, updated_at)
                VALUES ({c1Id}, {appt1Id}, {patientId}, 'FINALIZED', 'FIRST_VISIT', 0, 'UNPAID', 'INR', '2026-12-20T09:15:00Z', '2026-12-20T09:00:00Z', '2026-12-20T09:15:00Z');
                """);
        }

        await using (var upgraded = CreateContext(paths.DatabasePath))
        {
            await upgraded.MigrateWithBackupAsync(paths.DatabasePath, backupDir);
            Assert.Empty(await upgraded.Database.GetPendingMigrationsAsync());

            var existing = await upgraded.Appointments.AsNoTracking().SingleAsync(a => a.Id == appt1Id);
            Assert.Equal("FIRST_VISIT", existing.VisitType);
            Assert.Null(existing.FollowUpOfConsultationId);

            upgraded.Appointments.Add(new Appointment
            {
                Id = appt2Id, PatientId = patientId,
                ScheduledStartUtc = "2026-12-22T09:00:00Z", ScheduledEndUtc = "2026-12-22T09:15:00Z",
                Status = "SCHEDULED", Version = 1, IsWalkIn = false,
                VisitType = "FOLLOW_UP", FollowUpOfConsultationId = c1Id,
                CreatedAt = "2026-12-22T09:00:00Z", UpdatedAt = "2026-12-22T09:00:00Z"
            });
            await upgraded.SaveChangesAsync();
        }

        await using var conn = new SqliteConnection($"Data Source={paths.DatabasePath}");
        await conn.OpenAsync();
        await using (var fkOn = conn.CreateCommand())
        {
            fkOn.CommandText = "PRAGMA foreign_keys = ON;";
            await fkOn.ExecuteNonQueryAsync();
        }

        await using (var badCmd = conn.CreateCommand())
        {
            badCmd.CommandText = "UPDATE appointments SET visit_type = 'BAD' WHERE id = @id;";
            badCmd.Parameters.AddWithValue("@id", appt2Id.ToString().ToUpperInvariant());
            await Assert.ThrowsAsync<SqliteException>(() => badCmd.ExecuteNonQueryAsync());
        }

        await using (var delCmd = conn.CreateCommand())
        {
            delCmd.CommandText = "DELETE FROM consultations WHERE id = @id;";
            delCmd.Parameters.AddWithValue("@id", c1Id.ToString().ToUpperInvariant());
            await delCmd.ExecuteNonQueryAsync();
        }

        await using (var checkCmd = conn.CreateCommand())
        {
            checkCmd.CommandText = "SELECT follow_up_of_consultation_id FROM appointments WHERE id = @id;";
            checkCmd.Parameters.AddWithValue("@id", appt2Id.ToString().ToUpperInvariant());
            var val = await checkCmd.ExecuteScalarAsync();
            Assert.True(val is DBNull or null);
        }
    }
}
