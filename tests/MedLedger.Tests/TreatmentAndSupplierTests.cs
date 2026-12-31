using MedLedger.Core.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Tests;

public class TreatmentAndSupplierTests
{
    [Fact]
    public async Task TreatmentService_Crud_Validation_Duplicates_And_Search()
    {
        using var fx = new TestFixture();

        // Validation errors on create
        Assert.Equal("VALIDATION", (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("  ", 100m))).Error?.Code);
        Assert.Equal("VALIDATION", (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("ECG", -5m))).Error?.Code);

        // Create rounds fee to 2 decimals
        var t1 = await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("  ECG Test  ", 350.556m));
        Assert.True(t1.IsSuccess);
        Assert.Equal("ECG Test", t1.Value!.Name);
        Assert.Equal(35056L, t1.Value.FeeMinor);

        var t2 = await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("Nebulization", 150m));
        Assert.True(t2.IsSuccess);

        // Case-insensitive duplicate rejected on create
        Assert.Equal("DUPLICATE", (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("ecg test", 200m))).Error?.Code);

        // Search filtering
        var match = await fx.Treatments.SearchAsync("nebul");
        Assert.Single(match);
        Assert.Equal(t2.Value!.Id, match[0].Id);

        // Update validation, not-found, duplicate, and success
        Assert.Equal("VALIDATION", (await fx.Treatments.UpdateAsync(t1.Value.Id, new TreatmentUpsertCommand("", 100m))).Error?.Code);
        Assert.Equal("VALIDATION", (await fx.Treatments.UpdateAsync(t1.Value.Id, new TreatmentUpsertCommand("X", -1m))).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Treatments.UpdateAsync(Guid.NewGuid(), new TreatmentUpsertCommand("X", 10m))).Error?.Code);
        Assert.Equal("DUPLICATE", (await fx.Treatments.UpdateAsync(t1.Value.Id, new TreatmentUpsertCommand("nebulization", 100m))).Error?.Code);

        var updated = await fx.Treatments.UpdateAsync(t1.Value.Id, new TreatmentUpsertCommand("12-Lead ECG", 400.25m));
        Assert.True(updated.IsSuccess);
        Assert.Equal("12-Lead ECG", updated.Value!.Name);
        Assert.Equal(40025L, updated.Value.FeeMinor);

        // Inactive rows hidden unless includeInactive is true
        t2.Value.IsActive = false;
        await fx.Db.SaveChangesAsync();
        Assert.Single(await fx.Treatments.SearchAsync(null, includeInactive: false));
        Assert.Equal(2, (await fx.Treatments.SearchAsync(null, includeInactive: true)).Count);

        // Delete unknown ID fails
        Assert.Equal("NOT_FOUND", (await fx.Treatments.DeleteAsync(Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public async Task TreatmentService_Delete_Preserves_Snapshot_On_Finalized_Consultation()
    {
        using var fx = new TestFixture();
        var tr = (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("Dressing", 250m))).Value!;
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Snap Patient", null, false, "FEMALE", null, "+919800010001",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Cut", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        var fin = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Cut", "Laceration", null, null, 450m, 0m, 0m, "PAID", "CASH", [],
            Treatments: [new ConsultationTreatmentDraft(tr.Id, tr.Name, 250m)]));
        Assert.True(fin.IsSuccess);

        var del = await fx.Treatments.DeleteAsync(tr.Id);
        Assert.True(del.IsSuccess);
        Assert.Empty(await fx.Treatments.SearchAsync(null, includeInactive: true));

        var saved = await fx.Db.ConsultationTreatments.AsNoTracking().SingleAsync();
        Assert.Null(saved.TreatmentId);
        Assert.Equal("Dressing", saved.NameSnapshot);
        Assert.Equal(25000L, saved.FeeSnapshotMinor);
    }

    [Fact]
    public async Task TreatmentService_Csv_Validation_And_Error_Handling()
    {
        using var fx = new TestFixture();
        Assert.Equal("VALIDATION", (await fx.Treatments.ExportTreatmentsCsvAsync("  ")).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Treatments.ImportTreatmentsCsvAsync(Path.Combine(fx.Paths.RootDirectory, "missing.csv"))).Error?.Code);

        var emptyCsv = Path.Combine(fx.Paths.RootDirectory, "empty_tr.csv");
        await File.WriteAllTextAsync(emptyCsv, "name,fee\n");
        Assert.Equal("EMPTY_CSV", (await fx.Treatments.ImportTreatmentsCsvAsync(emptyCsv)).Error?.Code);

        var badHeaderCsv = Path.Combine(fx.Paths.RootDirectory, "bad_hdr_tr.csv");
        await File.WriteAllTextAsync(badHeaderCsv, "title,amount\nECG,100\n");
        Assert.Equal("VALIDATION", (await fx.Treatments.ImportTreatmentsCsvAsync(badHeaderCsv)).Error?.Code);

        var mixedCsv = Path.Combine(fx.Paths.RootDirectory, "mixed_tr.csv");
        await File.WriteAllLinesAsync(mixedCsv,
        [
            "name,fee,is_active",
            "   ",
            ",100,true",
            "NoFee,,true",
            "BadFee,xyz,true",
            "NegFee,-5,true",
            "Valid One,120.5,true",
            "valid one,200,true",
            "Inactive One,50,false"
        ]);
        var res = await fx.Treatments.ImportTreatmentsCsvAsync(mixedCsv);
        Assert.True(res.IsSuccess);
        Assert.Equal(2, res.Value!.ImportedCount);
        Assert.Equal(5, res.Value.SkippedCount);
        Assert.Equal(5, res.Value.Errors.Count);
        Assert.Single(await fx.Treatments.SearchAsync(null, includeInactive: false));
        Assert.Equal(2, (await fx.Treatments.SearchAsync(null, includeInactive: true)).Count);
    }

    [Fact]
    public async Task SupplierService_GetById_SearchByPhoneAndGst_Validation_And_CsvErrors()
    {
        using var fx = new TestFixture();

        Assert.Equal("NOT_FOUND", (await fx.Suppliers.GetByIdAsync(Guid.NewGuid())).Error?.Code);
        Assert.Equal("VALIDATION", (await fx.Suppliers.CreateAsync(new SupplierUpsertCommand("  ", null, null, null, null))).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Suppliers.UpdateAsync(Guid.NewGuid(), new SupplierUpsertCommand("X", null, null, null, null))).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Suppliers.SetActiveAsync(Guid.NewGuid(), false)).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Suppliers.DeleteAsync(Guid.NewGuid())).Error?.Code);

        var s1 = (await fx.Suppliers.CreateAsync(new SupplierUpsertCommand("Apex Pharma", "+919812345678", "Delhi", "07aaaca1234a1z5", null))).Value!;
        var s2 = (await fx.Suppliers.CreateAsync(new SupplierUpsertCommand("BioMed Corp", "+919800009999", "Mumbai", "27bbbcb9876b1z2", null))).Value!;
        Assert.Equal("VALIDATION", (await fx.Suppliers.UpdateAsync(s1.Id, new SupplierUpsertCommand("", null, null, null, null))).Error?.Code);
        Assert.Equal("DUPLICATE", (await fx.Suppliers.UpdateAsync(s1.Id, new SupplierUpsertCommand("biomed corp", null, null, null, null))).Error?.Code);

        var fetched = await fx.Suppliers.GetByIdAsync(s1.Id);
        Assert.True(fetched.IsSuccess);
        Assert.Equal("Apex Pharma", fetched.Value!.Name);

        Assert.Single(await fx.Suppliers.SearchAsync("981234"));
        Assert.Single(await fx.Suppliers.SearchAsync("bbbcb"));
        Assert.Equal(2, (await fx.Suppliers.SearchAsync(null)).Count);

        // CSV error paths
        Assert.Equal("VALIDATION", (await fx.Suppliers.ExportSuppliersCsvAsync("")).Error?.Code);
        Assert.Equal("NOT_FOUND", (await fx.Suppliers.ImportSuppliersCsvAsync(Path.Combine(fx.Paths.RootDirectory, "nope.csv"))).Error?.Code);

        var emptyCsv = Path.Combine(fx.Paths.RootDirectory, "empty_sup.csv");
        await File.WriteAllTextAsync(emptyCsv, "name,phone\n");
        Assert.Equal("EMPTY_CSV", (await fx.Suppliers.ImportSuppliersCsvAsync(emptyCsv)).Error?.Code);

        var badHeader = Path.Combine(fx.Paths.RootDirectory, "bad_hdr_sup.csv");
        await File.WriteAllTextAsync(badHeader, "company,phone\nAcme,123\n");
        Assert.Equal("VALIDATION", (await fx.Suppliers.ImportSuppliersCsvAsync(badHeader)).Error?.Code);

        var mixed = Path.Combine(fx.Paths.RootDirectory, "mixed_sup.csv");
        await File.WriteAllLinesAsync(mixed,
        [
            "name,phone,is_active",
            "   ",
            ",+919999999999,true",
            "Apex Pharma,+919812345678,true",
            "Gamma Labs,+919700001111,false"
        ]);
        var imp = await fx.Suppliers.ImportSuppliersCsvAsync(mixed);
        Assert.True(imp.IsSuccess);
        Assert.Equal(1, imp.Value!.ImportedCount);
        Assert.Equal(2, imp.Value.SkippedCount);
        Assert.Equal(s2.Id, (await fx.Suppliers.GetByIdAsync(s2.Id)).Value!.Id);
    }
}
