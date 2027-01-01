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
        Assert.True(backup.IsSuccess, $"{backup.Error?.Code}: {backup.Error?.Message}");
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

    [Fact]
    public async Task Restock_Payment_Tracking_And_Earnings_CashFlow_Work()
    {
        using var fx = new TestFixture();
        var today = DateOnly.FromDateTime(DateTime.Now);

        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Meera Joshi", null, false, "FEMALE", null, "+919877770011",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-PAY1", "Amox", null, null, null, null, 5m, 10m, "TABLET", null, null, 10m, 2m))).Value!;

        // 1) Restock UNPAID with supplier details + explicit bill total
        var unpaid = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(
            20m, "TABLET", null, null, "Supplier order",
            TotalCost: 95m, SupplierName: "Apollo Pharma", SupplierPhone: "+919800001111",
            PaymentStatus: "UNPAID", PaymentMode: null));
        Assert.True(unpaid.IsSuccess);
        Assert.Equal("UNPAID", unpaid.Value!.PaymentStatus);
        Assert.Null(unpaid.Value.PaidAt);
        Assert.Null(unpaid.Value.PaymentMode);
        Assert.Equal("Apollo Pharma", unpaid.Value.SupplierName);
        Assert.Equal("+919800001111", unpaid.Value.SupplierPhone);
        Assert.Equal(9500, unpaid.Value.TotalCostMinor);

        // 2) Restock PAID without explicit TotalCost -> auto-computes qty * unit cost (10 * 5 = 50)
        var paid = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(
            10m, "TABLET", null, null, "Walk-in buy",
            TotalCost: null, SupplierName: "MedPlus", SupplierPhone: null,
            PaymentStatus: "PAID", PaymentMode: "UPI"));
        Assert.True(paid.IsSuccess);
        Assert.Equal("PAID", paid.Value!.PaymentStatus);
        Assert.Equal("UPI", paid.Value.PaymentMode);
        Assert.NotNull(paid.Value.PaidAt);
        Assert.Equal(5000, paid.Value.TotalCostMinor);

        // Only-unpaid ledger filter returns only the unpaid row
        var unpaidLedger = await fx.Inventory.GetLedgerAsync(med.Id, 1, 50, onlyUnpaid: true);
        Assert.Single(unpaidLedger.Items);
        Assert.Equal(unpaid.Value.Id, unpaidLedger.Items[0].Id);

        // Finalize a paid consultation for ₹300
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;
        Assert.True((await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 300m, 0m, 0m, "PAID", "CASH", []))).IsSuccess);

        var earnBefore = await fx.Analytics.GetEarningsAnalyticsAsync(today, today, "INR");
        Assert.Equal(300m, earnBefore.TotalRevenue);
        Assert.Equal(50m, earnBefore.StockSpendPaid);
        Assert.Equal(95m, earnBefore.StockPayableUnpaid);
        Assert.Equal(250m, earnBefore.NetCashFlow);

        // Mark unpaid restock paid via CARD -> moves from payable to spend
        var marked = await fx.Inventory.MarkRestockPaidAsync(unpaid.Value.Id, "CARD");
        Assert.True(marked.IsSuccess);
        Assert.Equal("PAID", marked.Value!.PaymentStatus);
        Assert.Equal("CARD", marked.Value.PaymentMode);

        // Already paid guard
        Assert.Equal("ALREADY_PAID", (await fx.Inventory.MarkRestockPaidAsync(unpaid.Value.Id, "CASH")).Error?.Code);

        var earnAfter = await fx.Analytics.GetEarningsAnalyticsAsync(today, today, "INR");
        Assert.Equal(145m, earnAfter.StockSpendPaid);
        Assert.Equal(0m, earnAfter.StockPayableUnpaid);
        Assert.Equal(155m, earnAfter.NetCashFlow);

        // Update supplier & payment details on an existing restock row
        var edited = await fx.Inventory.UpdateRestockDetailsAsync(paid.Value.Id, new UpdateRestockDetailsCommand(
            60m, "Updated Pharma", "+919900002222", "UNPAID", null));
        Assert.True(edited.IsSuccess);
        Assert.Equal("Updated Pharma", edited.Value!.SupplierName);
        Assert.Equal("+919900002222", edited.Value.SupplierPhone);
        Assert.Equal("UNPAID", edited.Value.PaymentStatus);
        Assert.Null(edited.Value.PaidAt);
        Assert.Null(edited.Value.PaymentMode);
        Assert.Equal(6000, edited.Value.TotalCostMinor);

        // Supplier table keeps all created/auto-upserted suppliers
        var suppliers = await fx.Inventory.GetSuppliersAsync();
        Assert.Equal(3, suppliers.Count);
        Assert.Contains(suppliers, s => s.Name == "Apollo Pharma" && s.Phone == "+919800001111");
        Assert.Contains(suppliers, s => s.Name == "MedPlus");
        Assert.Contains(suppliers, s => s.Name == "Updated Pharma" && s.Phone == "+919900002222");
    }

    [Fact]
    public async Task SupplierService_Crud_Summaries_And_Rename_Sync_Work()
    {
        using var fx = new TestFixture();
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-SUP", "Paracetamol", null, null, null, null, 2m, 5m, "TABLET", null, null, 10m, 2m))).Value!;

        var created = await fx.Suppliers.CreateAsync(new SupplierUpsertCommand("Sun Pharma", "+919800001234", "Pune", "27aabcu9603r1zm", "Net 15"));
        Assert.True(created.IsSuccess);
        Assert.Equal("27AABCU9603R1ZM", created.Value!.GstNumber);

        // Duplicate name rejected (case-insensitive)
        var dup = await fx.Suppliers.CreateAsync(new SupplierUpsertCommand("sun pharma", null, null, null, null));
        Assert.Equal("DUPLICATE", dup.Error?.Code);

        // Restock auto-links by name
        var r1 = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(
            10m, "TABLET", null, null, "Order 1", 200m, "sun pharma", null, "PAID", "UPI"));
        var r2 = await fx.Inventory.RestockAsync(med.Id, new RestockCommand(
            15m, "TABLET", null, null, "Order 2", 350m, "Sun Pharma", null, "UNPAID", null));
        Assert.Equal(created.Value.Id, r1.Value!.SupplierId);
        Assert.Equal(created.Value.Id, r2.Value!.SupplierId);

        var summary = (await fx.Suppliers.SearchAsync("Sun")).Single();
        Assert.Equal(2, summary.RestockCount);
        Assert.Equal(200m, summary.TotalPaid);
        Assert.Equal(350m, summary.TotalUnpaid);

        var unpaidOnly = await fx.Suppliers.GetTransactionsAsync(created.Value.Id, onlyUnpaid: true);
        Assert.Single(unpaidOnly);
        Assert.Equal(r2.Value.Id, unpaidOnly[0].Id);

        // Renaming supplier syncs snapshots on linked stock_transactions
        var upd = await fx.Suppliers.UpdateAsync(created.Value.Id, new SupplierUpsertCommand("Sun Distributors", "+919811119999", "Mumbai", "27AABCU9603R1ZM", null));
        Assert.True(upd.IsSuccess);
        var txAfter = await fx.Db.StockTransactions.FindAsync(r1.Value.Id);
        Assert.Equal("Sun Distributors", txAfter!.SupplierName);
        Assert.Equal("+919811119999", txAfter.SupplierPhone);

        // Archive hides from default search & autocomplete
        Assert.True((await fx.Suppliers.SetActiveAsync(created.Value.Id, false)).IsSuccess);
        Assert.Empty(await fx.Suppliers.SearchAsync(null, includeInactive: false));
        Assert.Empty(await fx.Inventory.GetSuppliersAsync());
        Assert.Single(await fx.Suppliers.SearchAsync(null, includeInactive: true));
    }

    [Fact]
    public async Task SaveDraft_Validates_GivenNow_And_Recovers_Cleanly()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Test Patient", null, false, "MALE", null, "+919800001234",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-CROC1", "Crocine", null, null, null, null, 2m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;

        // Initial valid draft save (7 prescribed, 7 dispensed)
        var initial = await fx.Consultations.SaveDraftAsync(draft.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 100m, null, 0m, null, null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", "1 tab", "0-0-1", "Oral", "7 days", "After meal", 7m, 7m)]));
        Assert.True(initial.IsSuccess);

        // Invalid: Given Now (8) > Total Qty (7) -> friendly validation error, NOT EF/SQLite exception
        var invalid = await fx.Consultations.SaveDraftAsync(draft.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 100m, null, 0m, null, null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", "1 tab", "0-0-1", "Oral", "7 days", "After meal", 7m, 8m)]));
        Assert.True(invalid.IsFailure);
        Assert.Equal("VALIDATION", invalid.Error!.Code);
        Assert.Contains("cannot be more than Total Qty", invalid.Error.Message);

        // Follow-up valid save (Given Now = 5) succeeds without 'Collection was modified'
        var recovered = await fx.Consultations.SaveDraftAsync(draft.Id, new SaveConsultationCommand(
            null, "Fever", "Viral", null, null, 100m, null, 0m, null, null,
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", "1 tab", "0-0-1", "Oral", "7 days", "After meal", 7m, 5m)]));
        Assert.True(recovered.IsSuccess);
        Assert.Single(recovered.Value!.PrescriptionItems);
        Assert.Equal(5000, recovered.Value.PrescriptionItems.Single().QuantityDispensedMilli);
    }

    [Fact]
    public async Task Finalize_Waived_MedicineAndTreatment_KeepsItems_And_ZeroCharge()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Waive Test", null, false, "FEMALE", null, "+919800001299",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "MED-WAIVE1", "Paracetamol", null, null, null, null, 2m, 10m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(10m, "TABLET", "B1", null, null));
        var treatment = (await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("Dressing", 300m))).Value!;
        var appt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, DateTimeOffset.UtcNow, 15, "Cut", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(appt.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(appt.Id)).Value!;

        // Explicit 0m waives medicines (vs null which auto-calculates 5 * 10 = 50), and 0m treatment fee keeps treatment on visit.
        var fin = await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Cut", "Minor laceration", null, null,
            200m, 0m, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, med.Id, med.GenericName, "TABLET", "IN_CLINIC", "1 tab", "1-0-1", "Oral", "3 days", null, 6m, 5m)],
            Treatments: [new ConsultationTreatmentDraft(treatment.Id, treatment.Name, 0m)]));
        Assert.True(fin.IsSuccess);
        Assert.Equal(200_00L, fin.Value!.Consultation.ConsultationFeeMinor);
        Assert.Equal(0L, fin.Value.Consultation.MedicineChargeMinor);
        Assert.Single(fin.Value.Consultation.Treatments);
        Assert.Equal(0L, fin.Value.Consultation.Treatments.Single().FeeSnapshotMinor);
        Assert.Single(fin.Value.StockDeltas);
        Assert.Equal(5m, fin.Value.StockDeltas[0].NewBalance);

        var inv = await fx.Reports.GenerateInvoicePdfAsync(draft.Id, "A4");
        Assert.True(inv.IsSuccess);
    }

    [Fact]
    public async Task CsvExportImport_Medicines_Suppliers_And_Treatments_RoundTrip()
    {
        using var fx = new TestFixture();

        // Medicines: create with comma/quotes in fields + pack config, export, wipe via second fixture? Just export & re-import dedup + new row.
        var med = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "EXP-001", "Ibuprofen, 400mg", "Brufen", "Pain", "Tablet", "Abbott \"IN\"",
            2.50m, 5.75m, "TABLET", "STRIP", 10m, 20m, 5m))).Value!;
        await fx.Inventory.RestockAsync(med.Id, new RestockCommand(30m, "TABLET", "B1", null, null));

        var medCsv = Path.Combine(fx.Paths.RootDirectory, "meds_export.csv");
        var medExp = await fx.Inventory.ExportMedicinesCsvAsync(medCsv);
        Assert.True(medExp.IsSuccess);
        Assert.Equal(1, medExp.Value);

        // Re-importing same file skips duplicate SKU cleanly.
        var medDup = await fx.Inventory.ImportMedicinesCsvAsync(medCsv);
        Assert.True(medDup.IsSuccess);
        Assert.Equal(0, medDup.Value!.ImportedCount);
        Assert.Equal(1, medDup.Value.SkippedCount);

        // Import into a clean DB verifies full round-trip of quoted fields, cost/price, and pack config.
        using var fx2 = new TestFixture();
        var medImp = await fx2.Inventory.ImportMedicinesCsvAsync(medCsv);
        Assert.True(medImp.IsSuccess);
        Assert.Equal(1, medImp.Value!.ImportedCount);
        var loadedMed = (await fx2.Inventory.SearchMedicinesAsync("EXP-001")).Single();
        Assert.Equal("Ibuprofen, 400mg", loadedMed.GenericName);
        Assert.Equal("Abbott \"IN\"", loadedMed.Manufacturer);
        Assert.Equal(250L, loadedMed.UnitCostMinor);
        Assert.Equal(575L, loadedMed.UnitPriceMinor);
        Assert.Equal("STRIP", loadedMed.PackUnit);
        Assert.Equal(10_000L, loadedMed.PackSizeMilli);
        Assert.Equal(30_000L, loadedMed.CurrentQuantityMilli);

        // Suppliers round-trip + dedup.
        Assert.True((await fx.Suppliers.CreateAsync(new SupplierUpsertCommand(
            "Apollo, Pharma", "+919800001111", "12 MG Road, Pune", "27aabcu9603r1zm", "Net 15 days"))).IsSuccess);
        var supCsv = Path.Combine(fx.Paths.RootDirectory, "suppliers.csv");
        var supExp = await fx.Suppliers.ExportSuppliersCsvAsync(supCsv);
        Assert.True(supExp.IsSuccess);
        Assert.Equal(1, supExp.Value);
        Assert.Equal(0, (await fx.Suppliers.ImportSuppliersCsvAsync(supCsv)).Value!.ImportedCount);
        Assert.Equal(1, (await fx2.Suppliers.ImportSuppliersCsvAsync(supCsv)).Value!.ImportedCount);
        var loadedSup = (await fx2.Suppliers.SearchAsync("Apollo")).Single().Supplier;
        Assert.Equal("Apollo, Pharma", loadedSup.Name);
        Assert.Equal("27AABCU9603R1ZM", loadedSup.GstNumber);
        Assert.Equal("12 MG Road, Pune", loadedSup.Address);

        // Treatments round-trip + dedup + invalid fee skip.
        Assert.True((await fx.Treatments.CreateAsync(new TreatmentUpsertCommand("Abhyanga, Full Body", 1250.50m))).IsSuccess);
        var trCsv = Path.Combine(fx.Paths.RootDirectory, "treatments.csv");
        var trExp = await fx.Treatments.ExportTreatmentsCsvAsync(trCsv);
        Assert.True(trExp.IsSuccess);
        Assert.Equal(1, trExp.Value);
        Assert.Equal(0, (await fx.Treatments.ImportTreatmentsCsvAsync(trCsv)).Value!.ImportedCount);
        await File.AppendAllTextAsync(trCsv, "Bad Fee,-10,true\n");
        var trImp = await fx2.Treatments.ImportTreatmentsCsvAsync(trCsv);
        Assert.True(trImp.IsSuccess);
        Assert.Equal(1, trImp.Value!.ImportedCount);
        Assert.Equal(1, trImp.Value.SkippedCount);
        var loadedTr = (await fx2.Treatments.SearchAsync("Abhyanga")).Single();
        Assert.Equal("Abhyanga, Full Body", loadedTr.Name);
        Assert.Equal(1250_50L, loadedTr.FeeMinor);
    }

    [Fact]
    public async Task SafeDelete_ProtectsHistory_And_AllowsMistakeCleanup()
    {
        using var fx = new TestFixture();

        // 1. Mistaken medicine with single opening restock can be deleted.
        var junkMed = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "DEL-JUNK", "Junk Med", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.RestockAsync(junkMed.Id, new RestockCommand(5m, "TABLET", "B1", null, null));
        Assert.True((await fx.Inventory.DeleteMedicineAsync(junkMed.Id)).IsSuccess);
        Assert.Empty(await fx.Inventory.SearchMedicinesAsync("DEL-JUNK", includeInactive: true));

        // 2. Supplier delete succeeds while preserving snapshot on past restock.
        var realMed = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand(
            "DEL-REAL", "Real Med", null, null, null, null, 2m, 5m, "TABLET", null, null, 10m, 2m))).Value!;
        var tx1 = (await fx.Inventory.RestockAsync(realMed.Id, new RestockCommand(10m, "TABLET", "B1", null, null, 20m, "TempSup", "+919000000001", "PAID", "CASH"))).Value!;
        var tx2 = (await fx.Inventory.RestockAsync(realMed.Id, new RestockCommand(6m, "TABLET", "B2", null, null, 12m, "TempSup", "+919000000001", "UNPAID", null))).Value!;
        var sup = (await fx.Suppliers.SearchAsync("TempSup")).Single().Supplier;
        Assert.True((await fx.Suppliers.DeleteAsync(sup.Id)).IsSuccess);
        Assert.Empty(await fx.Suppliers.SearchAsync("TempSup", includeInactive: true));
        var ledgerAfterSupDel = (await fx.Inventory.GetLedgerAsync(realMed.Id)).Items;
        Assert.All(ledgerAfterSupDel, t => { Assert.Null(t.SupplierId); Assert.Equal("TempSup", t.SupplierName); });

        // 3. Delete one restock entry recomputes balances; deleting when it would go negative is blocked.
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Del Patient", null, false, "MALE", null, "+919800005555",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var apptDraft = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(30), 15, "Check", null, false, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(apptDraft.Id, "CHECKED_IN");
        var draft = (await fx.Consultations.GetOrCreateDraftAsync(apptDraft.Id)).Value!;
        Assert.True((await fx.Consultations.FinalizeAsync(draft.Id, new SaveConsultationCommand(
            null, "Check", "OK", null, null, 100m, null, 0m, "PAID", "CASH",
            [new PrescriptionItemDraft(null, realMed.Id, realMed.GenericName, "TABLET", "IN_CLINIC", "1", "1-0-0", "Oral", "1 day", null, 8m, 8m)]))).IsSuccess);

        // Balance is 10 + 6 - 8 = 8. Removing tx1 (+10) would drop balance to -2 -> blocked.
        Assert.False((await fx.Inventory.DeleteRestockAsync(tx1.Id)).IsSuccess);
        // Removing tx2 (+6) leaves 10 - 8 = 2 -> succeeds.
        Assert.True((await fx.Inventory.DeleteRestockAsync(tx2.Id)).IsSuccess);
        Assert.Equal(2_000L, (await fx.Inventory.GetByIdAsync(realMed.Id)).Value!.CurrentQuantityMilli);

        // Medicine with finalized Rx history cannot be deleted.
        Assert.Equal("HAS_HISTORY", (await fx.Inventory.DeleteMedicineAsync(realMed.Id)).Error?.Code);

        // 4. Finalized appointment and patient with finalized visit cannot be deleted.
        Assert.Equal("HAS_HISTORY", (await fx.Appointments.DeleteAsync(apptDraft.Id)).Error?.Code);
        Assert.Equal("HAS_HISTORY", (await fx.Patients.DeleteAsync(p.Id)).Error?.Code);

        // 5. Unvisited patient + draft appointment can be deleted cleanly.
        var junkP = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Junk Patient", null, false, "FEMALE", null, "+919800006666",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var junkAppt = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            junkP.Id, DateTimeOffset.UtcNow.AddHours(2), 15, "Mistake", null, false, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(junkAppt.Id, "CHECKED_IN");
        _ = await fx.Consultations.GetOrCreateDraftAsync(junkAppt.Id);
        Assert.True((await fx.Appointments.DeleteAsync(junkAppt.Id)).IsSuccess);

        var junkAppt2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            junkP.Id, DateTimeOffset.UtcNow.AddHours(3), 15, "Mistake 2", null, false, true))).Value!;
        Assert.True((await fx.Patients.DeleteAsync(junkP.Id)).IsSuccess);
        Assert.False((await fx.Patients.GetByIdAsync(junkP.Id)).IsSuccess);
        Assert.Empty(await fx.Appointments.GetByPatientAsync(junkP.Id));
        Assert.NotEqual(Guid.Empty, junkAppt2.Id);
    }

    [Fact]
    public async Task Consultation_FollowUp_AutoDetection_Links_Root_Episode_And_Respects_Window()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Episode Patient", "1990-05-10", false, "FEMALE", null, "+919800007777",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        // Visit 1: no prior history -> FIRST_VISIT with null root
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var d1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        Assert.Equal("FIRST_VISIT", d1.VisitType);
        Assert.Null(d1.FollowUpOfConsultationId);

        var fin1 = await fx.Consultations.FinalizeAsync(d1.Id, new SaveConsultationCommand(
            null, "Fever", "Viral Fever", "Rest", null, 500m, 0m, 0m, "PAID", "CASH", [], VisitType: "FIRST_VISIT"));
        Assert.True(fin1.IsSuccess);
        var rootId = fin1.Value!.Consultation.Id;

        // Visit 2 (within default 7-day window): auto-detects FOLLOW_UP linked to rootId
        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(30), 15, "Recheck", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a2.Id, "CHECKED_IN");
        var d2 = (await fx.Consultations.GetOrCreateDraftAsync(a2.Id)).Value!;
        Assert.Equal("FOLLOW_UP", d2.VisitType);
        Assert.Equal(rootId, d2.FollowUpOfConsultationId);

        var fin2 = await fx.Consultations.FinalizeAsync(d2.Id, new SaveConsultationCommand(
            null, "Recheck", "Improving", "Continue rest", null, 0m, 0m, 0m, "WAIVED", null, [],
            VisitType: "FOLLOW_UP", FollowUpOfConsultationId: rootId));
        Assert.True(fin2.IsSuccess);
        Assert.Equal("FOLLOW_UP", fin2.Value!.Consultation.VisitType);
        Assert.Equal(rootId, fin2.Value.Consultation.FollowUpOfConsultationId);

        // Visit 3 (after Follow-Up #1): must still point to original rootId, NOT d2
        var a3 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(60), 15, "Second recheck", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a3.Id, "CHECKED_IN");
        var d3 = (await fx.Consultations.GetOrCreateDraftAsync(a3.Id)).Value!;
        Assert.Equal("FOLLOW_UP", d3.VisitType);
        Assert.Equal(rootId, d3.FollowUpOfConsultationId);

        // Window = 0 disables auto-detection (manual only)
        await fx.Settings.SaveAsync(new Dictionary<string, string> { [MedLedger.SharedKernel.SettingsKeys.FollowUpWindowDays] = "0" });
        var a4 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(90), 15, "Manual check", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a4.Id, "CHECKED_IN");
        var d4 = (await fx.Consultations.GetOrCreateDraftAsync(a4.Id)).Value!;
        Assert.Equal("FIRST_VISIT", d4.VisitType);
        Assert.Null(d4.FollowUpOfConsultationId);

        // Manual override persists via SaveDraftAsync
        var saved = await fx.Consultations.SaveDraftAsync(d4.Id, new SaveConsultationCommand(
            null, "Manual check", "Still linked", null, null, 200m, null, 0m, "UNPAID", null, [],
            VisitType: "FOLLOW_UP", FollowUpOfConsultationId: rootId));
        Assert.True(saved.IsSuccess);
        Assert.Equal("FOLLOW_UP", saved.Value!.VisitType);
        Assert.Equal(rootId, saved.Value.FollowUpOfConsultationId);

        // Backdated finalized visits outside 7-day window -> FIRST_VISIT; future scheduled FollowUpDate -> FOLLOW_UP
        await fx.Settings.SaveAsync(new Dictionary<string, string> { [MedLedger.SharedKernel.SettingsKeys.FollowUpWindowDays] = "7" });
        var rootRow = await fx.Db.Consultations.FindAsync(rootId);
        rootRow!.FinalizedAt = DateTimeOffset.UtcNow.AddDays(-25).ToString("yyyy-MM-ddTHH:mm:ssZ");
        rootRow.FollowUpDate = null;
        var lastRow = await fx.Db.Consultations.FindAsync(fin2.Value.Consultation.Id);
        lastRow!.FinalizedAt = DateTimeOffset.UtcNow.AddDays(-20).ToString("yyyy-MM-ddTHH:mm:ssZ");
        lastRow.FollowUpDate = null;
        await fx.Db.SaveChangesAsync();

        var a5 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(120), 15, "New illness", null, true, false))).Value!;
        await fx.Appointments.UpdateStatusAsync(a5.Id, "CHECKED_IN");
        var d5 = (await fx.Consultations.GetOrCreateDraftAsync(a5.Id)).Value!;
        Assert.Equal("FIRST_VISIT", d5.VisitType);
        Assert.Null(d5.FollowUpOfConsultationId);

        // Scheduled follow-up date today or future keeps it a FOLLOW_UP even outside window
        lastRow.FollowUpDate = DateOnly.FromDateTime(DateTime.Now.AddDays(2)).ToString("yyyy-MM-dd");
        await fx.Db.SaveChangesAsync();

        var a6 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(150), 15, "Scheduled review", null, true, true))).Value!;
        await fx.Appointments.UpdateStatusAsync(a6.Id, "CHECKED_IN");
        var d6 = (await fx.Consultations.GetOrCreateDraftAsync(a6.Id)).Value!;
        Assert.Equal("FOLLOW_UP", d6.VisitType);
        Assert.Equal(rootId, d6.FollowUpOfConsultationId);
    }

    [Fact]
    public async Task Appointment_VisitType_Explicit_Choice_Inherited_By_Consultation_And_Update_Syncs_Draft()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Booking Choice Patient", "1992-01-01", false, "MALE", null, "+919800008888",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;

        // First finalized visit today
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow, 15, "Fever", null, true, false, "FIRST_VISIT"))).Value!;
        await fx.Appointments.UpdateStatusAsync(a1.Id, "CHECKED_IN");
        var d1 = (await fx.Consultations.GetOrCreateDraftAsync(a1.Id)).Value!;
        var fin1 = (await fx.Consultations.FinalizeAsync(d1.Id, new SaveConsultationCommand(
            null, "Fever", "Viral Fever", null, null, 500m, 0m, 0m, "PAID", "CASH", [], VisitType: "FIRST_VISIT"))).Value!;
        var rootId = fin1.Consultation.Id;

        // Explicitly book a NEW FIRST_VISIT inside the 7-day window -> must NOT be overridden to FOLLOW_UP
        var a2Start = DateTimeOffset.UtcNow.AddMinutes(30);
        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, a2Start, 15, "Skin rash", null, false, false, "FIRST_VISIT"))).Value!;
        Assert.Equal("FIRST_VISIT", a2.VisitType);
        Assert.Null(a2.FollowUpOfConsultationId);
        await fx.Appointments.UpdateStatusAsync(a2.Id, "CHECKED_IN");
        var d2 = (await fx.Consultations.GetOrCreateDraftAsync(a2.Id)).Value!;
        Assert.Equal("FIRST_VISIT", d2.VisitType);
        Assert.Null(d2.FollowUpOfConsultationId);

        // Edit that checked-in appointment to FOLLOW_UP linked to rootId -> syncs to its DRAFT consultation
        var upd = await fx.Appointments.UpdateAsync(a2.Id, new UpdateAppointmentCommand(
            a2Start, 15, "Actually fever follow-up", null, false, "FOLLOW_UP", rootId));
        Assert.True(upd.IsSuccess);
        Assert.Equal("FOLLOW_UP", upd.Value!.VisitType);
        Assert.Equal(rootId, upd.Value.FollowUpOfConsultationId);

        var syncedDraft = (await fx.Consultations.GetByIdAsync(d2.Id)).Value!;
        Assert.Equal("FOLLOW_UP", syncedDraft.VisitType);
        Assert.Equal(rootId, syncedDraft.FollowUpOfConsultationId);

        // Explicitly book a FOLLOW_UP walk-in -> Consultation draft inherits it directly
        var a3 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(
            p.Id, DateTimeOffset.UtcNow.AddMinutes(60), 15, "Follow-up", null, true, true, "FOLLOW_UP", rootId))).Value!;
        await fx.Appointments.UpdateStatusAsync(a3.Id, "CHECKED_IN");
        var d3 = (await fx.Consultations.GetOrCreateDraftAsync(a3.Id)).Value!;
        Assert.Equal("FOLLOW_UP", d3.VisitType);
        Assert.Equal(rootId, d3.FollowUpOfConsultationId);
    }
}
