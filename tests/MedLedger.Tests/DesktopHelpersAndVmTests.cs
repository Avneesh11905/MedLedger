using MedLedger.Core.Contracts;
using MedLedger.Desktop.Helpers;
using MedLedger.Desktop.ViewModels;
using MedLedger.SharedKernel;

namespace MedLedger.Tests;

public class DesktopHelpersAndVmTests
{
    [Theory]
    [InlineData("Once a day (1-0-0)", "5 days", 5)]
    [InlineData("Afternoon only (0-1-0)", "3 days", 3)]
    [InlineData("Night only (0-0-1)", "10 days", 10)]
    [InlineData("Morning & Night (1-0-1)", "5 days", 10)]
    [InlineData("3 times a day (1-1-1)", "7 days", 21)]
    [InlineData("Once a day (1-0-0)", "1 month", 30)]
    [InlineData("Once only (STAT)", "Once only", 1)]
    public void PrescriptionLineVm_Estimates_Tablet_Quantities(string freq, string duration, decimal expected)
    {
        var vm = new PrescriptionLineVm { Unit = "TABLET", Frequency = freq, Duration = duration };
        vm.RecalculateEstimatedQuantity();
        Assert.Equal(expected, vm.QuantityPrescribed);
        Assert.Equal(expected, vm.QuantityDispensed);
    }

    [Fact]
    public void PrescriptionLineVm_Estimates_Syrups_Drops_And_Injections_Correctly()
    {
        // ML syrup: dose * doses/day * days
        var syrupMl = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "ML",
            Dosage = "5 ml",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        syrupMl.SuppressAutoQty = false;
        syrupMl.RecalculateEstimatedQuantity();
        Assert.Equal(50m, syrupMl.QuantityPrescribed);
        Assert.Equal(50m, syrupMl.QuantityDispensed);

        // Decimal ml dose
        syrupMl.Dosage = "2.5 ml";
        syrupMl.Frequency = "Once a day (1-0-0)";
        syrupMl.Duration = "3 days";
        Assert.Equal(7.5m, syrupMl.QuantityPrescribed);

        // BOTTLE syrup must stay manual (do not multiply into 10 bottles!)
        var bottle = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "BOTTLE",
            Dosage = "10 ml",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        bottle.SuppressAutoQty = false;
        bottle.RecalculateEstimatedQuantity();
        Assert.Equal(1m, bottle.QuantityPrescribed);
        Assert.Equal(1m, bottle.QuantityDispensed);

        // Drops stocked in DROP
        var drops = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "DROP",
            Dosage = "2 drops",
            Frequency = "3 times a day (1-1-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        drops.SuppressAutoQty = false;
        drops.RecalculateEstimatedQuantity();
        Assert.Equal(30m, drops.QuantityPrescribed);

        // Injection STAT ampoule/vial -> 1
        var injection = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "AMPOULE",
            Frequency = "Once only (STAT)",
            Duration = "Once only",
            QuantityPrescribed = 5,
            QuantityDispensed = 5
        };
        injection.SuppressAutoQty = false;
        injection.RecalculateEstimatedQuantity();
        Assert.Equal(1m, injection.QuantityPrescribed);
    }

    [Fact]
    public void PrescriptionLineVm_Preserves_Saved_And_Manually_Diverged_Quantities()
    {
        // SuppressAutoQty preserves saved values when loading
        var loaded = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "TABLET",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 6,
            QuantityDispensed = 4
        };
        loaded.SuppressAutoQty = false;
        Assert.Equal(6m, loaded.QuantityPrescribed);
        Assert.Equal(4m, loaded.QuantityDispensed);

        // Manual divergence: updating duration changes Total Qty without overwriting Given Now
        loaded.Duration = "7 days";
        Assert.Equal(14m, loaded.QuantityPrescribed);
        Assert.Equal(4m, loaded.QuantityDispensed);

        // SOS / Ongoing leave existing quantities untouched
        loaded.Frequency = "As needed (SOS)";
        Assert.Equal(14m, loaded.QuantityPrescribed);
        loaded.Frequency = "Morning & Night (1-0-1)";
        loaded.Duration = "Ongoing";
        Assert.Equal(14m, loaded.QuantityPrescribed);
    }

    [Theory]
    [InlineData("CHECKED_IN", 30, null)]
    [InlineData("CANCELLED", 30, null)]
    [InlineData("NO_SHOW", 30, null)]
    [InlineData("SCHEDULED", 0, null)]
    [InlineData("SCHEDULED", -10, null)]
    [InlineData("SCHEDULED", 0.3, "OVERDUE 1m")]
    [InlineData("CONFIRMED", 15, "OVERDUE 15m")]
    [InlineData("SCHEDULED", 125, "OVERDUE 2h 5m")]
    [InlineData("CONFIRMED", 1440, "OVERDUE 1d+")]
    [InlineData("SCHEDULED", 4320, "OVERDUE 3d+")]
    public void AppointmentTiming_GetOverdueLabel_Formats_And_Filters_Statuses(string status, double minutesPastEnd, string? expected)
    {
        var endUtc = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var nowUtc = endUtc.AddMinutes(minutesPastEnd);
        var label = AppointmentTiming.GetOverdueLabel(status, UtcTime.FormatUtc(endUtc), nowUtc);
        Assert.Equal(expected, label);
    }

    [Fact]
    public void ClinicIconHelper_WriteIcoBytes_Writes_Valid_MultiSize_Header()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"medledger-ico-{Guid.NewGuid():N}.ico");
        try
        {
            var entries = new[]
            {
                (16, 16, new byte[] { 1, 2, 3 }),
                (256, 128, new byte[] { 4, 5, 6, 7 })
            };
            ClinicIconHelper.WriteIcoBytes(entries, tmp);

            var data = File.ReadAllBytes(tmp);
            Assert.Equal(6 + 32 + 3 + 4, data.Length);
            Assert.Equal(0, BitConverter.ToUInt16(data, 0)); // reserved
            Assert.Equal(1, BitConverter.ToUInt16(data, 2)); // ICO type
            Assert.Equal(2, BitConverter.ToUInt16(data, 4)); // image count

            // Entry 1: 16x16 at offset 38, length 3
            Assert.Equal(16, data[6]);
            Assert.Equal(16, data[7]);
            Assert.Equal(3u, BitConverter.ToUInt32(data, 6 + 8));
            Assert.Equal(38u, BitConverter.ToUInt32(data, 6 + 12));

            // Entry 2: 256 encoded as 0, height 128 at offset 41, length 4
            Assert.Equal(0, data[22]);
            Assert.Equal(128, data[23]);
            Assert.Equal(4u, BitConverter.ToUInt32(data, 22 + 8));
            Assert.Equal(41u, BitConverter.ToUInt32(data, 22 + 12));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private sealed class NoOpFileDialogService : IFileDialogService
    {
        public Task<string?> PickOpenFileAsync(string title, string filterName, params string[] extensions) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExt, string filterName, params string[] extensions) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task ConsultationViewModel_AutoSaves_Draft_Changes_And_Flushes_Immediately()
    {
        using var fx = new TestFixture();
        var patient = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Auto Save Patient", "1990-01-01", false, "MALE", null, "+919900112233",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            patient.Id, DateTimeOffset.UtcNow, 15, "Cough", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");

        var vm = new ConsultationViewModel(fx.Consultations, fx.Inventory, fx.Reports, fx.Patients, new NoOpFileDialogService(), fx.Settings, fx.Treatments)
        {
            AutoSaveDebounce = TimeSpan.FromMilliseconds(50)
        };

        await vm.OpenAppointmentAsync(appt.Id);
        Assert.False(vm.HasPendingAutoSave);
        Assert.Equal("Auto-save on", vm.AutoSaveStatus);

        // Selecting payment status stays intact across auto-saves (not overwritten by SaveDraftAsync)
        vm.PaymentStatus = "PAID";
        vm.PaymentMode = "UPI";

        // Editing clinical field triggers debounced auto-save
        vm.DiagnosisSummary = "Viral Fever";
        vm.CustomMedicineName = "Paracetamol 500mg";
        await vm.AddCustomExternalAsync();
        Assert.True(vm.HasPendingAutoSave);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!vm.AutoSaveStatus.StartsWith("Draft saved ", StringComparison.Ordinal) && DateTime.UtcNow < deadline)
            await Task.Delay(25);
        Assert.False(vm.HasPendingAutoSave);
        Assert.StartsWith("Draft saved ", vm.AutoSaveStatus);
        Assert.Equal("PAID", vm.PaymentStatus);
        Assert.Equal("UPI", vm.PaymentMode);
        Assert.Single(vm.Items);

        // Editing an item property triggers auto-save; FlushPendingDraftAsync saves before debounce
        vm.AutoSaveDebounce = TimeSpan.FromSeconds(10);
        vm.Items[0].Instructions = "After dinner";
        Assert.True(vm.HasPendingAutoSave);

        await vm.FlushPendingDraftAsync();
        Assert.False(vm.HasPendingAutoSave);

        var reloaded = (await fx.Consultations.GetByIdAsync(vm.ConsultationId!.Value)).Value!;
        Assert.Equal("Viral Fever", reloaded.DiagnosisSummary);
        Assert.Single(reloaded.PrescriptionItems);
        Assert.Equal("After dinner", reloaded.PrescriptionItems.First().Instructions);
        Assert.Equal("DRAFT", reloaded.Status);
    }

    [Fact]
    public async Task ConsultationViewModel_Finalize_Cancels_Pending_AutoSave_Cleanly()
    {
        using var fx = new TestFixture();
        var patient = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Finalize Auto Patient", "1992-05-05", false, "FEMALE", null, "+919900445566",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            patient.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");

        var vm = new ConsultationViewModel(fx.Consultations, fx.Inventory, fx.Reports, fx.Patients, new NoOpFileDialogService(), fx.Settings, fx.Treatments)
        {
            AutoSaveDebounce = TimeSpan.FromSeconds(10)
        };

        await vm.OpenAppointmentAsync(appt.Id);
        vm.DiagnosisSummary = "Migraine";
        Assert.True(vm.HasPendingAutoSave);

        await vm.FinalizeAsync();
        Assert.True(vm.IsFinalized);
        Assert.False(vm.HasPendingAutoSave);
        Assert.Equal("", vm.AutoSaveStatus);

        var reloaded = (await fx.Consultations.GetByIdAsync(vm.ConsultationId!.Value)).Value!;
        Assert.Equal("FINALIZED", reloaded.Status);
        Assert.Equal("Migraine", reloaded.DiagnosisSummary);
    }

    [Fact]
    public async Task ConsultationViewModel_WaiveAndUnwaive_Medicines_RestoresPrice()
    {
        using var fx = new TestFixture();
        var patient = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Waive VM Patient", "1990-01-01", false, "MALE", null, "+919900445577",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-WV-VM", "Crocine", null, null, null, null, 2m, 4.70m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(10m, "TABLET", "B1", null, null));
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            patient.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var treatment = (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("Abhyanga", 1000m))).Value!;

        var vm = new ConsultationViewModel(fx.Consultations, fx.Inventory, fx.Reports, fx.Patients, new NoOpFileDialogService(), fx.Settings, fx.Treatments)
        {
            AutoSaveDebounce = TimeSpan.FromMilliseconds(20)
        };

        await vm.OpenAppointmentAsync(appt.Id);
        vm.SelectedCatalogMedicine = vm.CatalogMedicines.Single(m => m.Id == med.Id);
        await vm.AddFromCatalogAsync();
        vm.Items[0].QuantityPrescribed = 5m;
        vm.Items[0].QuantityDispensed = 5m;
        vm.SelectedCatalogTreatment = vm.CatalogTreatments.Single(t => t.Id == treatment.Id);
        vm.AddTreatment();

        // Draft auto-mode: waiving keeps MedicineCharge at 0 and unwaiving stays in auto-mode showing 23.50.
        Assert.Equal(23.50m, vm.EffectiveMedicineCharge);
        vm.WaiveMedicineCharge = true;
        Assert.Equal(0m, vm.EffectiveMedicineCharge);
        vm.WaiveMedicineCharge = false;
        Assert.Equal(0m, vm.MedicineCharge);
        Assert.Equal(23.50m, vm.EffectiveMedicineCharge);

        // Finalize with auto-charge (23.50), then waive and unwaive live -> restores 23.50.
        await vm.FinalizeAsync();
        Assert.Equal(23.50m, vm.MedicineCharge);
        vm.WaiveMedicineCharge = true;
        Assert.Equal(0m, vm.MedicineCharge);
        Assert.Equal(0m, vm.EffectiveMedicineCharge);
        vm.WaiveMedicineCharge = false;
        Assert.Equal(23.50m, vm.MedicineCharge);
        Assert.Equal(23.50m, vm.EffectiveMedicineCharge);

        // Reopen a finalized consultation that was saved as waived (0.00), then unwaive -> restores from Rx estimate.
        vm.WaiveMedicineCharge = true;
        await vm.FlushPendingDraftAsync();
        await vm.OpenAppointmentAsync(appt.Id);
        Assert.True(vm.WaiveMedicineCharge);
        Assert.Equal(0m, vm.MedicineCharge);
        vm.WaiveMedicineCharge = false;
        Assert.Equal(23.50m, vm.MedicineCharge);
        Assert.Equal(23.50m, vm.EffectiveMedicineCharge);

        // Post-finalize treatment waive -> saves 0 fee snapshot, reopens waived, and unwaiving restores 1000.
        Assert.Equal(1000m, vm.EffectiveTreatmentsTotal);
        vm.WaiveTreatmentCharge = true;
        Assert.Equal(0m, vm.EffectiveTreatmentsTotal);
        await vm.FlushPendingDraftAsync();
        var waivedDb = (await fx.Consultations.GetByIdAsync(vm.ConsultationId!.Value)).Value!;
        Assert.Equal(0L, waivedDb.Treatments.Single().FeeSnapshotMinor);

        await vm.OpenAppointmentAsync(appt.Id);
        Assert.True(vm.WaiveTreatmentCharge);
        Assert.Equal(0m, vm.EffectiveTreatmentsTotal);
        vm.WaiveTreatmentCharge = false;
        Assert.Equal(1000m, vm.EffectiveTreatmentsTotal);
        await vm.FlushPendingDraftAsync();
        var restoredDb = (await fx.Consultations.GetByIdAsync(vm.ConsultationId!.Value)).Value!;
        Assert.Equal(1000_00L, restoredDb.Treatments.Single().FeeSnapshotMinor);
    }
}
