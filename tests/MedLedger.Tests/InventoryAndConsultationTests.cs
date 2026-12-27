using System.IO.Compression;
using MedLedger.Core.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MedLedger.Tests;

public class InventoryAndConsultationTests
{
    [Fact]
    public async Task Inventory_PackUnit_Restock_And_Countable_Validation()
    {
        using var fx = new TestFixture();
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-PARA-500", "Paracetamol", "Calpol", "Analgesic", "500mg", "GSK",
            1.50m, 3.00m, "TABLET", "STRIP", 10m, 20m, 5m))).Value!;

        var badFraction = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(2.5m, "TABLET", "B1", "2027-01-01", null));
        Assert.False(badFraction.IsSuccess);

        var ok = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(3m, "STRIP", "B1", "2027-01-01", "Opening"));
        Assert.True(ok.IsSuccess);
        Assert.Equal(30_000L, ok.Value!.BalanceAfterMilli);
    }

    [Fact]
    public async Task Inventory_Update_Adjust_Archive_And_Ledger_Paging_Work()
    {
        using var fx = new TestFixture();
        var m1 = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "SKU-1", "Cetirizine", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 3m))).Value!;
        await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "SKU-2", "Ibuprofen", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 3m));

        // Duplicate SKU rejected
        var dupSku = await fx.Inventory.UpdateAsync(m1.Id, new MedicineUpsertCommand(
            "SKU-2", "Cetirizine", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 3m));
        Assert.False(dupSku.IsSuccess);

        // Threshold update writes audit log
        var upd = await fx.Inventory.UpdateAsync(m1.Id, new MedicineUpsertCommand(
            "SKU-1", "Cetirizine", "Zyrtec", null, null, null, 1m, 3m, "TABLET", null, null, 15m, 5m));
        Assert.True(upd.IsSuccess);
        Assert.Contains(await fx.Db.AuditLogs.Select(a => a.Action).ToListAsync(), a => a == "THRESHOLD_UPDATED");

        // Adjustments require reason and cannot go negative
        await fx.Inventory.RestockAsync(m1.Id, new RestockCommand(10m, "TABLET", "B1", null, null));
        Assert.False((await fx.Inventory.AdjustStockAsync(m1.Id, new AdjustStockCommand("MANUAL_ADJUSTMENT_OUT", 2m, ""))).IsSuccess);
        Assert.False((await fx.Inventory.AdjustStockAsync(m1.Id, new AdjustStockCommand("MANUAL_ADJUSTMENT_OUT", 50m, "Too much"))).IsSuccess);
        Assert.True((await fx.Inventory.AdjustStockAsync(m1.Id, new AdjustStockCommand("EXPIRED_WRITE_OFF", 4m, "Expired"))).IsSuccess);
        Assert.True((await fx.Inventory.AdjustStockAsync(m1.Id, new AdjustStockCommand("MANUAL_ADJUSTMENT_IN", 2m, "Found"))).IsSuccess);

        var page1 = await fx.Inventory.GetLedgerAsync(m1.Id, page: 1, pageSize: 2);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);

        // Archive filters out from default search
        Assert.True((await fx.Inventory.SetActiveAsync(m1.Id, false)).IsSuccess);
        Assert.DoesNotContain(await fx.Inventory.SearchMedicinesAsync("Cetirizine"), m => m.Id == m1.Id);
        Assert.Contains(await fx.Inventory.SearchMedicinesAsync("Cetirizine", includeInactive: true), m => m.Id == m1.Id);
    }

    [Fact]
    public async Task Inventory_CsvImport_Imports_Valid_And_Skips_Invalid_Rows()
    {
        using var fx = new TestFixture();
        var csvPath = Path.Combine(fx.Paths.RootDirectory, "meds.csv");
        await File.WriteAllLinesAsync(csvPath,
        [
            "sku,generic_name,base_unit,opening_qty,low_threshold,critical_threshold,unit_price",
            "CSV-001,Azithromycin,TABLET,25,10,2,12.50",
            "CSV-001,Duplicate Azithro,TABLET,10,5,1,10.00",
            "BAD-COLS,OnlyTwo",
            "BAD-NUM,BadQty,TABLET,abc,10,2",
            "BAD-THR,BadThresholds,TABLET,10,2,5"
        ]);

        var res = await fx.Inventory.ImportMedicinesCsvAsync(csvPath);
        Assert.True(res.IsSuccess);
        Assert.Equal(1, res.Value!.ImportedCount);
        Assert.Equal(4, res.Value.SkippedCount);

        var imported = (await fx.Inventory.SearchMedicinesAsync("CSV-001")).Single();
        Assert.Equal(25_000L, imported.CurrentQuantityMilli);
        Assert.Equal(1_250L, imported.UnitPriceMinor);
    }

    [Fact]
    public async Task Consultation_Finalize_Deducts_Stock_And_Reversal_Runs_Once()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Vikram Patel", "1985-01-01", false, "MALE", null, "+919800000003",
            null, "vikram@example.com", null, null, null, null, null, null, "NONE", true))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-AMOX-500", "Amoxicillin", null, "Antibiotic", "500mg", null,
            5m, 10m, "CAPSULE", null, null, 10m, 3m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(20m, "CAPSULE", "B2", "2027-06-01", null));

        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, start, 15, "Infection", null, false, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");

        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        var fin = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            "BP 120/80", "Throat pain", "Acute pharyngitis", "Rest", null,
            500m, null, 100m, "PAID", "UPI",
            [
                new PrescriptionItemDraft(null, med.Id, med.GenericName, "CAPSULE", "IN_CLINIC", "500mg", "1-0-1", "Oral", "5 days", "After meal", 10m, 6m),
                new PrescriptionItemDraft(null, null, "Vitamin C", "TABLET", "EXTERNAL_PHARMACY", "500mg", "0-1-0", "Oral", "10 days", null, 10m, 0m)
            ]));
        Assert.True(fin.IsSuccess);
        Assert.Single(fin.Value!.StockDeltas);
        Assert.Equal(14m, fin.Value.StockDeltas[0].NewBalance);
        Assert.Equal(60_00L, fin.Value.Consultation.MedicineChargeMinor);

        // Finalized consultation is immutable; addendums and billing updates are allowed
        var emptyCmd = new SaveConsultationCommand(null, null, null, null, null, 0m, 0m, 0m, "UNPAID", null, []);
        Assert.False((await fx.Consultations.SaveDraftAsync(draft.Id, emptyCmd)).IsSuccess);
        Assert.False((await fx.Consultations.DiscardDraftAsync(draft.Id)).IsSuccess);
        Assert.True((await fx.Consultations.AddAddendumAsync(draft.Id, "Follow-up note")).IsSuccess);
        Assert.True((await fx.Consultations.UpdatePaymentAsync(draft.Id, "WAIVED")).IsSuccess);
        Assert.Contains(await fx.Db.AuditLogs.Select(a => a.Action).ToListAsync(), a => a == "BILLING_ADJUSTED");

        // Generate PDF report
        var pdf = await fx.Reports.GeneratePdfAsync(draft.Id, "A4");
        Assert.True(pdf.IsSuccess);
        Assert.False(Path.IsPathRooted(pdf.Value!.LocalFilePath));
        var absPath = (await fx.Reports.GetAbsolutePathAsync(pdf.Value.Id)).Value!;
        Assert.True(File.Exists(absPath));
        Assert.True(new FileInfo(absPath).Length > 500);

        // Reverse dispensed stock once; second attempt must fail
        var inClinicItem = fin.Value.Consultation.PrescriptionItems.Single(i => i.DispensingSource == "IN_CLINIC");
        var rev1 = await fx.Inventory.ReverseDispensedStockAsync(inClinicItem.Id, "Wrong strength");
        Assert.True(rev1.IsSuccess);
        Assert.Equal(20_000L, rev1.Value!.BalanceAfterMilli);

        var rev2 = await fx.Inventory.ReverseDispensedStockAsync(inClinicItem.Id, "Retry reversal");
        Assert.False(rev2.IsSuccess);

        var reloadedConsult = await fx.Consultations.GetByIdAsync(draft.Id);
        Assert.True(reloadedConsult.IsSuccess);
        var reloadedItem = reloadedConsult.Value!.PrescriptionItems.Single(i => i.Id == inClinicItem.Id);
        Assert.Contains(reloadedItem.StockTransactions, t => t.TxType == "RETURN_REVERSAL");

        // Undo return re-deducts stock once; second undo must fail
        var undo1 = await fx.Inventory.UndoReturnStockAsync(inClinicItem.Id, "Returned by mistake");
        Assert.True(undo1.IsSuccess);
        Assert.Equal(14_000L, undo1.Value!.BalanceAfterMilli);
        Assert.Equal("ALREADY_UNDONE", (await fx.Inventory.UndoReturnStockAsync(inClinicItem.Id, "Retry undo")).Error?.Code);

        var afterUndo = await fx.Consultations.GetByIdAsync(draft.Id);
        var afterUndoItem = afterUndo.Value!.PrescriptionItems.Single(i => i.Id == inClinicItem.Id);
        Assert.Contains(afterUndoItem.StockTransactions, t => t.TxType == "MANUAL_ADJUSTMENT_OUT");

        // Backup zip includes data/medledger.db
        var zipPath = Path.Combine(fx.Paths.RootDirectory, "test-backup.zip");
        var backup = await fx.Backup.CreateBackupZipAsync(zipPath);
        Assert.True(backup.IsSuccess);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName.Replace('\\', '/') == "data/medledger.db");
    }

    [Fact]
    public async Task Consultation_Finalize_Rejects_Invalid_Stock_Discount_And_Payment()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Dev Joshi", null, false, "MALE", null, "+919844444444",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-LOW", "Zinc", null, null, null, null, 2m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(2m, "TABLET", "B1", null, null));

        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Deficiency", null, false, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;

        // Insufficient stock
        var lowStock = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, null, null, null, null, 100m, null, 0m, "UNPAID", null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 5m, 5m)]));
        Assert.Equal("INSUFFICIENT_STOCK", lowStock.Error?.Code);

        // Unit mismatch
        var unitMismatch = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, null, null, null, null, 100m, null, 0m, "UNPAID", null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "ML", "IN_CLINIC", null, null, null, null, null, 1m, 1m)]));
        Assert.Equal("UNIT_MISMATCH", unitMismatch.Error?.Code);

        // Discount exceeding gross
        var badDiscount = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, null, null, null, null, 100m, 0m, 150m, "UNPAID", null, []));
        Assert.False(badDiscount.IsSuccess);

        // PAID with net > 0 requires payment mode
        var noMode = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, null, null, null, null, 100m, 0m, 0m, "PAID", null, []));
        Assert.False(noMode.IsSuccess);
    }

    [Fact]
    public async Task UndoReturnStock_Fails_When_Current_Stock_Insufficient()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Anil Kumar", null, false, "MALE", null, "+919844444499",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-UNDO", "Dolo", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(10m, "TABLET", "B1", null, null));

        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        var fin = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 100m, null, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", null, null, null, null, null, 6m, 6m)]));
        Assert.True(fin.IsSuccess);

        var item = fin.Value!.Consultation.PrescriptionItems.Single();
        Assert.True((await fx.Inventory.ReverseDispensedStockAsync(item.Id, "Error")).IsSuccess); // balance now 10

        // Consume 8 tabs via adjustment so only 2 remain (cannot re-deduct 6)
        Assert.True((await fx.Inventory.AdjustStockAsync(med.Id, new AdjustStockCommand("MANUAL_ADJUSTMENT_OUT", 8m, "Used elsewhere"))).IsSuccess);

        var undo = await fx.Inventory.UndoReturnStockAsync(item.Id, "Undo attempt");
        Assert.Equal("INSUFFICIENT_STOCK", undo.Error?.Code);
    }
}
