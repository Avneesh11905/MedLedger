using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class InventoryService(MedLedgerDbContext db) : IInventoryService
{
    public async Task<IReadOnlyList<Medicine>> SearchMedicinesAsync(string? query, string? statusFilter = null, bool includeInactive = false, CancellationToken ct = default)
    {
        var q = db.Medicines.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(m => m.IsActive);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(m => m.GenericName.ToLower().Contains(term)
                          || (m.BrandName != null && m.BrandName.ToLower().Contains(term))
                          || m.Sku.ToLower().Contains(term));
        }

        var list = await q.OrderBy(m => m.CreatedAt).ThenBy(m => m.GenericName).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(statusFilter) && !string.Equals(statusFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            list = string.Equals(statusFilter, "LOW_OR_CRITICAL", StringComparison.OrdinalIgnoreCase)
                ? list.Where(m => StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli) is StockStatus.LowStock or StockStatus.Critical).ToList()
                : list.Where(m => StockStatus.Compute(m.CurrentQuantityMilli, m.LowThresholdMilli, m.CriticalThresholdMilli) == statusFilter).ToList();
        }

        return list;
    }

    public async Task<Result<Medicine>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var m = await db.Medicines.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return m is null ? Result<Medicine>.Failure("NOT_FOUND", "Medicine not found.") : Result<Medicine>.Success(m);
    }

    public async Task<Result<Medicine>> CreateAsync(MedicineUpsertCommand cmd, CancellationToken ct = default)
    {
        var err = ValidateMedicine(cmd);
        if (err is not null) return Result<Medicine>.Failure("VALIDATION", err);

        var sku = cmd.Sku.Trim().ToUpperInvariant();
        if (await db.Medicines.AnyAsync(m => m.Sku == sku, ct))
            return Result<Medicine>.Failure("DUPLICATE_SKU", $"SKU '{sku}' already exists.");

        var now = UtcTime.NowUtc();
        var med = new Medicine
        {
            Id = Guid.NewGuid(),
            Sku = sku,
            GenericName = cmd.GenericName.Trim(),
            BrandName = cmd.BrandName?.Trim(),
            Category = cmd.Category?.Trim(),
            StrengthForm = cmd.StrengthForm?.Trim(),
            Manufacturer = cmd.Manufacturer?.Trim(),
            UnitCostMinor = cmd.UnitCost.HasValue ? ScaledMath.ToMinorUnits(cmd.UnitCost.Value) : null,
            UnitPriceMinor = cmd.UnitPrice.HasValue ? ScaledMath.ToMinorUnits(cmd.UnitPrice.Value) : null,
            BaseUnit = cmd.BaseUnit.ToUpperInvariant(),
            PackUnit = string.IsNullOrWhiteSpace(cmd.PackUnit) ? null : cmd.PackUnit.ToUpperInvariant(),
            PackSizeMilli = cmd.PackSize.HasValue ? ScaledMath.ToMilliUnits(cmd.PackSize.Value) : null,
            CurrentQuantityMilli = 0,
            LowThresholdMilli = ScaledMath.ToMilliUnits(cmd.LowThreshold),
            CriticalThresholdMilli = ScaledMath.ToMilliUnits(cmd.CriticalThreshold),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Medicines.Add(med);
        await db.SaveChangesAsync(ct);
        return Result<Medicine>.Success(med);
    }

    public async Task<Result<Medicine>> UpdateAsync(Guid id, MedicineUpsertCommand cmd, CancellationToken ct = default)
    {
        var err = ValidateMedicine(cmd);
        if (err is not null) return Result<Medicine>.Failure("VALIDATION", err);

        var med = await db.Medicines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (med is null) return Result<Medicine>.Failure("NOT_FOUND", "Medicine not found.");

        var newSku = cmd.Sku.Trim();
        if (!string.Equals(med.Sku, newSku, StringComparison.OrdinalIgnoreCase) &&
            await db.Medicines.AnyAsync(x => x.Id != id && x.Sku == newSku, ct))
            return Result<Medicine>.Failure("DUPLICATE_SKU", $"Medicine ID / Code '{newSku}' is already used by another medicine.");

        var oldLow = med.LowThresholdMilli;
        var oldCrit = med.CriticalThresholdMilli;
        var newLow = ScaledMath.ToMilliUnits(cmd.LowThreshold);
        var newCrit = ScaledMath.ToMilliUnits(cmd.CriticalThreshold);
        var now = UtcTime.NowUtc();

        med.Sku = newSku;
        med.GenericName = cmd.GenericName.Trim();
        med.BrandName = cmd.BrandName?.Trim();
        med.Category = cmd.Category?.Trim();
        med.StrengthForm = cmd.StrengthForm?.Trim();
        med.Manufacturer = cmd.Manufacturer?.Trim();
        med.UnitCostMinor = cmd.UnitCost.HasValue ? ScaledMath.ToMinorUnits(cmd.UnitCost.Value) : null;
        med.UnitPriceMinor = cmd.UnitPrice.HasValue ? ScaledMath.ToMinorUnits(cmd.UnitPrice.Value) : null;
        med.PackUnit = string.IsNullOrWhiteSpace(cmd.PackUnit) ? null : cmd.PackUnit.ToUpperInvariant();
        med.PackSizeMilli = cmd.PackSize.HasValue ? ScaledMath.ToMilliUnits(cmd.PackSize.Value) : null;
        med.LowThresholdMilli = newLow;
        med.CriticalThresholdMilli = newCrit;
        med.UpdatedAt = now;

        if (oldLow != newLow || oldCrit != newCrit)
        {
            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
                Action = "THRESHOLD_UPDATED",
                EntityType = "medicine",
                EntityId = med.Id,
                DiffJson = JsonSerializer.Serialize(new { oldLow, newLow, oldCrit, newCrit }),
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync(ct);
        return Result<Medicine>.Success(med);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var med = await db.Medicines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (med is null) return Result.Failure("NOT_FOUND", "Medicine not found.");
        var now = UtcTime.NowUtc();
        med.IsActive = isActive;
        med.UpdatedAt = now;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
            Action = isActive ? "MEDICINE_RESTORED" : "MEDICINE_ARCHIVED",
            EntityType = "medicine",
            EntityId = med.Id,
            DiffJson = JsonSerializer.Serialize(new { isActive }),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<StockTransaction>> RestockAsync(Guid id, RestockCommand cmd, CancellationToken ct = default)
    {
        if (cmd.Quantity <= 0) return Result<StockTransaction>.Failure("VALIDATION", "Restock quantity must be positive.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var med = await db.Medicines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (med is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Medicine not found.");

        long deltaMilli;
        var inputUnit = cmd.InputUnit.ToUpperInvariant();
        if (inputUnit == med.BaseUnit)
            deltaMilli = ScaledMath.ToMilliUnits(cmd.Quantity);
        else if (med.PackUnit is not null && inputUnit == med.PackUnit && med.PackSizeMilli.HasValue)
            deltaMilli = checked((long)Math.Round(cmd.Quantity * med.PackSizeMilli.Value, 0, MidpointRounding.AwayFromZero));
        else
            return Result<StockTransaction>.Failure("UNIT_MISMATCH", $"Unit '{inputUnit}' does not match base unit '{med.BaseUnit}' or pack unit '{med.PackUnit}'.");

        if (!ScaledMath.IsValidQuantityForUnit(med.BaseUnit, deltaMilli))
            return Result<StockTransaction>.Failure("VALIDATION", $"Countable unit '{med.BaseUnit}' requires whole-number quantities.");

        var now = UtcTime.NowUtc();
        string? paymentStatus = null;
        string? paymentMode = null;
        string? paidAt = null;
        if (!string.IsNullOrWhiteSpace(cmd.PaymentStatus))
        {
            paymentStatus = cmd.PaymentStatus.Trim().ToUpperInvariant();
            if (paymentStatus is not ("PAID" or "UNPAID"))
                return Result<StockTransaction>.Failure("VALIDATION", "Payment status must be PAID or UNPAID.");

            if (paymentStatus == "PAID")
            {
                paymentMode = string.IsNullOrWhiteSpace(cmd.PaymentMode) ? "CASH" : cmd.PaymentMode.Trim().ToUpperInvariant();
                if (!DomainConstants.ValidPaymentModes.Contains(paymentMode))
                    return Result<StockTransaction>.Failure("VALIDATION", "Invalid payment mode.");
                paidAt = now;
            }
        }

        long? totalCostMinor = null;
        if (cmd.TotalCost.HasValue)
        {
            if (cmd.TotalCost.Value < 0)
                return Result<StockTransaction>.Failure("VALIDATION", "Total cost cannot be negative.");
            totalCostMinor = ScaledMath.ToMinorUnits(cmd.TotalCost.Value);
        }
        else if (paymentStatus is not null && med.UnitCostMinor.HasValue)
        {
            totalCostMinor = ScaledMath.ComputeLineChargeMinor(deltaMilli, med.UnitCostMinor.Value);
        }

        var supplier = await SupplierService.GetOrCreateAsync(db, cmd.SupplierName, cmd.SupplierPhone, now, ct);

        med.CurrentQuantityMilli += deltaMilli;
        med.UpdatedAt = now;

        var entry = new StockTransaction
        {
            Id = Guid.NewGuid(),
            MedicineId = med.Id,
            TxType = "RESTOCK_IN",
            QuantityDeltaMilli = deltaMilli,
            BalanceAfterMilli = med.CurrentQuantityMilli,
            BatchNumber = cmd.BatchNumber?.Trim(),
            ExpiryDate = cmd.ExpiryDate,
            Reason = string.IsNullOrWhiteSpace(cmd.Reason) ? null : cmd.Reason.Trim(),
            TotalCostMinor = totalCostMinor,
            SupplierId = supplier?.Id,
            SupplierName = supplier?.Name,
            SupplierPhone = string.IsNullOrWhiteSpace(cmd.SupplierPhone) ? supplier?.Phone : cmd.SupplierPhone.Trim(),
            PaymentStatus = paymentStatus,
            PaymentMode = paymentMode,
            PaidAt = paidAt,
            CreatedAt = now
        };
        db.StockTransactions.Add(entry);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<Result<StockTransaction>> AdjustStockAsync(Guid id, AdjustStockCommand cmd, CancellationToken ct = default)
    {
        if (cmd.Quantity <= 0) return Result<StockTransaction>.Failure("VALIDATION", "Quantity must be positive.");
        if (string.IsNullOrWhiteSpace(cmd.Reason)) return Result<StockTransaction>.Failure("VALIDATION", "Reason is mandatory for stock adjustments.");
        if (cmd.TxType is not ("MANUAL_ADJUSTMENT_IN" or "MANUAL_ADJUSTMENT_OUT" or "EXPIRED_WRITE_OFF"))
            return Result<StockTransaction>.Failure("VALIDATION", "Invalid adjustment transaction type.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var med = await db.Medicines.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (med is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Medicine not found.");

        var mag = ScaledMath.ToMilliUnits(cmd.Quantity);
        if (!ScaledMath.IsValidQuantityForUnit(med.BaseUnit, mag))
            return Result<StockTransaction>.Failure("VALIDATION", $"Countable unit '{med.BaseUnit}' requires whole-number quantities.");

        var signedDelta = cmd.TxType == "MANUAL_ADJUSTMENT_IN" ? mag : -mag;
        if (med.CurrentQuantityMilli + signedDelta < 0)
            return Result<StockTransaction>.Failure("INSUFFICIENT_STOCK", $"Cannot reduce below zero. Available: {ScaledMath.FormatQuantity(med.CurrentQuantityMilli, med.BaseUnit)}.");

        var now = UtcTime.NowUtc();
        med.CurrentQuantityMilli += signedDelta;
        med.UpdatedAt = now;

        var entry = new StockTransaction
        {
            Id = Guid.NewGuid(),
            MedicineId = med.Id,
            TxType = cmd.TxType,
            QuantityDeltaMilli = signedDelta,
            BalanceAfterMilli = med.CurrentQuantityMilli,
            Reason = cmd.Reason.Trim(),
            CreatedAt = now
        };
        db.StockTransactions.Add(entry);
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
            Action = "STOCK_ADJUSTED",
            EntityType = "medicine",
            EntityId = med.Id,
            DiffJson = JsonSerializer.Serialize(new { cmd.TxType, signedDelta, reason = cmd.Reason.Trim() }),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<Result<StockTransaction>> ReverseDispensedStockAsync(Guid prescriptionItemId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result<StockTransaction>.Failure("VALIDATION", "Reason is mandatory for stock reversal.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var item = await db.PrescriptionItems.FirstOrDefaultAsync(p => p.Id == prescriptionItemId, ct);
        if (item is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Prescription item not found.");
        if (item.DispensingSource != "IN_CLINIC" || !item.StockDeducted || item.QuantityDispensedMilli <= 0 || item.MedicineId is null)
            return Result<StockTransaction>.Failure("NOT_REVERSIBLE", "Only stock-deducted IN_CLINIC items can be reversed.");

        if (await db.StockTransactions.AnyAsync(t => t.ReferencePrescriptionItemId == prescriptionItemId && t.TxType == "RETURN_REVERSAL", ct))
            return Result<StockTransaction>.Failure("ALREADY_REVERSED", "This prescription item has already been reversed.");

        var med = await db.Medicines.FirstAsync(m => m.Id == item.MedicineId.Value, ct);
        var now = UtcTime.NowUtc();
        med.CurrentQuantityMilli += item.QuantityDispensedMilli;
        med.UpdatedAt = now;

        var entry = new StockTransaction
        {
            Id = Guid.NewGuid(),
            MedicineId = med.Id,
            TxType = "RETURN_REVERSAL",
            QuantityDeltaMilli = item.QuantityDispensedMilli,
            BalanceAfterMilli = med.CurrentQuantityMilli,
            ReferenceConsultationId = item.ConsultationId,
            ReferencePrescriptionItemId = item.Id,
            Reason = reason.Trim(),
            CreatedAt = now
        };
        db.StockTransactions.Add(entry);

        var author = await CounterHelper.GetAuthorFallbackAsync(db, null, ct);
        db.ConsultationAddendums.Add(new ConsultationAddendum
        {
            Id = Guid.NewGuid(),
            ConsultationId = item.ConsultationId,
            AuthorName = author,
            NoteText = $"Stock reversed for {item.MedicineNameSnapshot}: +{ScaledMath.FormatQuantity(item.QuantityDispensedMilli, item.UnitSnapshot)}. Reason: {reason.Trim()}",
            CreatedAt = now
        });
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = author,
            Action = "STOCK_REVERSED",
            EntityType = "prescription_item",
            EntityId = item.Id,
            DiffJson = JsonSerializer.Serialize(new { restored = item.QuantityDispensedMilli, reason = reason.Trim() }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<Result<StockTransaction>> UndoReturnStockAsync(Guid prescriptionItemId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result<StockTransaction>.Failure("VALIDATION", "Reason is mandatory to undo a stock return.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var item = await db.PrescriptionItems.FirstOrDefaultAsync(p => p.Id == prescriptionItemId, ct);
        if (item is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Prescription item not found.");
        if (item.DispensingSource != "IN_CLINIC" || !item.StockDeducted || item.QuantityDispensedMilli <= 0 || item.MedicineId is null)
            return Result<StockTransaction>.Failure("NOT_REVERSIBLE", "Only stock-deducted IN_CLINIC items can have a return undone.");

        if (!await db.StockTransactions.AnyAsync(t => t.ReferencePrescriptionItemId == prescriptionItemId && t.TxType == "RETURN_REVERSAL", ct))
            return Result<StockTransaction>.Failure("NOT_RETURNED", "This prescription item has not been returned to stock.");

        if (await db.StockTransactions.AnyAsync(t => t.ReferencePrescriptionItemId == prescriptionItemId && t.TxType == "MANUAL_ADJUSTMENT_OUT", ct))
            return Result<StockTransaction>.Failure("ALREADY_UNDONE", "The return for this item has already been undone.");

        var med = await db.Medicines.FirstAsync(m => m.Id == item.MedicineId.Value, ct);
        if (med.CurrentQuantityMilli < item.QuantityDispensedMilli)
        {
            return Result<StockTransaction>.Failure(
                "INSUFFICIENT_STOCK",
                $"Cannot undo return: {med.GenericName} has only {ScaledMath.FormatQuantity(med.CurrentQuantityMilli, med.BaseUnit)} available (need {ScaledMath.FormatQuantity(item.QuantityDispensedMilli, med.BaseUnit)}).");
        }

        var now = UtcTime.NowUtc();
        med.CurrentQuantityMilli -= item.QuantityDispensedMilli;
        med.UpdatedAt = now;

        var entry = new StockTransaction
        {
            Id = Guid.NewGuid(),
            MedicineId = med.Id,
            TxType = "MANUAL_ADJUSTMENT_OUT",
            QuantityDeltaMilli = -item.QuantityDispensedMilli,
            BalanceAfterMilli = med.CurrentQuantityMilli,
            ReferenceConsultationId = item.ConsultationId,
            ReferencePrescriptionItemId = item.Id,
            Reason = reason.Trim(),
            CreatedAt = now
        };
        db.StockTransactions.Add(entry);

        var author = await CounterHelper.GetAuthorFallbackAsync(db, null, ct);
        db.ConsultationAddendums.Add(new ConsultationAddendum
        {
            Id = Guid.NewGuid(),
            ConsultationId = item.ConsultationId,
            AuthorName = author,
            NoteText = $"Stock return undone for {item.MedicineNameSnapshot}: -{ScaledMath.FormatQuantity(item.QuantityDispensedMilli, item.UnitSnapshot)}. Reason: {reason.Trim()}",
            CreatedAt = now
        });
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = author,
            Action = "STOCK_ADJUSTED",
            EntityType = "prescription_item",
            EntityId = item.Id,
            DiffJson = JsonSerializer.Serialize(new { action = "UNDO_RETURN", deducted = item.QuantityDispensedMilli, reason = reason.Trim() }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<Result<StockTransaction>> MarkRestockPaidAsync(Guid transactionId, string paymentMode, CancellationToken ct = default)
    {
        var mode = string.IsNullOrWhiteSpace(paymentMode) ? "CASH" : paymentMode.Trim().ToUpperInvariant();
        if (!DomainConstants.ValidPaymentModes.Contains(mode))
            return Result<StockTransaction>.Failure("VALIDATION", "Invalid payment mode.");

        await using var tx = await db.BeginImmediateAsync(ct);
        var entry = await db.StockTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (entry is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Stock transaction not found.");
        if (entry.TxType != "RESTOCK_IN")
            return Result<StockTransaction>.Failure("VALIDATION", "Only RESTOCK_IN transactions can be marked paid.");
        if (entry.PaymentStatus == "PAID")
            return Result<StockTransaction>.Failure("ALREADY_PAID", "This restock is already marked paid.");

        entry.PaymentStatus = "PAID";
        entry.PaymentMode = mode;
        entry.PaidAt = UtcTime.NowUtc();

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<Result<StockTransaction>> UpdateRestockDetailsAsync(Guid transactionId, UpdateRestockDetailsCommand cmd, CancellationToken ct = default)
    {
        if (cmd.TotalCost.HasValue && cmd.TotalCost.Value < 0)
            return Result<StockTransaction>.Failure("VALIDATION", "Total cost cannot be negative.");

        string? paymentStatus = null;
        string? paymentMode = null;
        if (!string.IsNullOrWhiteSpace(cmd.PaymentStatus))
        {
            paymentStatus = cmd.PaymentStatus.Trim().ToUpperInvariant();
            if (paymentStatus is not ("PAID" or "UNPAID"))
                return Result<StockTransaction>.Failure("VALIDATION", "Payment status must be PAID or UNPAID.");

            if (paymentStatus == "PAID")
            {
                paymentMode = string.IsNullOrWhiteSpace(cmd.PaymentMode) ? "CASH" : cmd.PaymentMode.Trim().ToUpperInvariant();
                if (!DomainConstants.ValidPaymentModes.Contains(paymentMode))
                    return Result<StockTransaction>.Failure("VALIDATION", "Invalid payment mode.");
            }
        }

        await using var tx = await db.BeginImmediateAsync(ct);
        var entry = await db.StockTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (entry is null) return Result<StockTransaction>.Failure("NOT_FOUND", "Stock transaction not found.");
        if (entry.TxType != "RESTOCK_IN")
            return Result<StockTransaction>.Failure("VALIDATION", "Only RESTOCK_IN transactions can be edited.");

        var supplier = await SupplierService.GetOrCreateAsync(db, cmd.SupplierName, cmd.SupplierPhone, UtcTime.NowUtc(), ct);

        entry.TotalCostMinor = cmd.TotalCost.HasValue ? ScaledMath.ToMinorUnits(cmd.TotalCost.Value) : null;
        entry.SupplierId = supplier?.Id;
        entry.SupplierName = supplier?.Name;
        entry.SupplierPhone = string.IsNullOrWhiteSpace(cmd.SupplierPhone) ? supplier?.Phone : cmd.SupplierPhone.Trim();
        entry.PaymentStatus = paymentStatus;
        entry.PaymentMode = paymentStatus == "PAID" ? paymentMode : null;
        if (paymentStatus == "PAID")
            entry.PaidAt ??= UtcTime.NowUtc();
        else
            entry.PaidAt = null;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StockTransaction>.Success(entry);
    }

    public async Task<PagedResult<StockTransaction>> GetLedgerAsync(Guid medicineId, int page = 1, int pageSize = 50, bool onlyUnpaid = false, CancellationToken ct = default)
    {
        var q = db.StockTransactions.AsNoTracking().Where(t => t.MedicineId == medicineId);
        if (onlyUnpaid)
            q = q.Where(t => t.TxType == "RESTOCK_IN" && t.PaymentStatus == "UNPAID");
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.CreatedAt)
            .Skip((Math.Max(page, 1) - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return new PagedResult<StockTransaction>(items, Math.Max(page, 1), pageSize, total);
    }

    public async Task<IReadOnlyList<SupplierOption>> GetSuppliersAsync(CancellationToken ct = default)
    {
        return await db.Suppliers.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new SupplierOption(s.Name, s.Phone))
            .ToListAsync(ct);
    }

    public async Task<Result<int>> ExportMedicinesCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Result<int>.Failure("VALIDATION", "Destination file path is required.");

        var q = db.Medicines.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(m => m.IsActive);
        var rows = await q.OrderBy(m => m.GenericName).ToListAsync(ct);

        string[] headers = ["sku", "generic_name", "base_unit", "opening_qty", "low_threshold", "critical_threshold", "unit_price", "brand_name", "category", "strength_form", "manufacturer", "unit_cost", "pack_unit", "pack_size", "is_active"];
        var dataRows = rows.Select(m => (IReadOnlyList<string?>)
        [
            m.Sku, m.GenericName, m.BaseUnit,
            CsvHelper.FormatDecimal(ScaledMath.FromMilliUnits(m.CurrentQuantityMilli)),
            CsvHelper.FormatDecimal(ScaledMath.FromMilliUnits(m.LowThresholdMilli)),
            CsvHelper.FormatDecimal(ScaledMath.FromMilliUnits(m.CriticalThresholdMilli)),
            m.UnitPriceMinor.HasValue ? CsvHelper.FormatMoney(m.UnitPriceMinor.Value) : "",
            m.BrandName, m.Category, m.StrengthForm, m.Manufacturer,
            m.UnitCostMinor.HasValue ? CsvHelper.FormatMoney(m.UnitCostMinor.Value) : "",
            m.PackUnit,
            m.PackSizeMilli.HasValue ? CsvHelper.FormatDecimal(ScaledMath.FromMilliUnits(m.PackSizeMilli.Value)) : "",
            m.IsActive ? "true" : "false"
        ]).ToList();

        if (ExcelHelper.IsExcelPath(filePath))
        {
            ExcelHelper.WriteWorkbook(
                filePath,
                "Medicines",
                headers,
                dataRows,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sku", "generic_name", "base_unit" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sku" });
            return Result<int>.Success(rows.Count);
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", headers));
        foreach (var r in dataRows)
            sb.AppendLine(string.Join(",", r.Select(CsvHelper.Escape)));

        await CsvHelper.WriteFileAsync(filePath, sb.ToString(), ct);
        return Result<int>.Success(rows.Count);
    }

    public async Task<Result<CsvImportResult>> ImportMedicinesCsvAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return Result<CsvImportResult>.Failure("NOT_FOUND", "File not found.");

        var records = ExcelHelper.ReadTabularFile(filePath);
        if (records.Count <= 1)
            return Result<CsvImportResult>.Failure("EMPTY_CSV", "Spreadsheet has no data rows.");

        var headers = CsvHelper.BuildHeaderMap(records[0]);
        var hasNamedHeaders = headers.ContainsKey("sku") && headers.ContainsKey("generic_name") && headers.ContainsKey("base_unit");

        string? Col(List<string> row, string name, int fallbackIndex)
        {
            if (hasNamedHeaders) return CsvHelper.Col(row, headers, name);
            return fallbackIndex < row.Count && !string.IsNullOrWhiteSpace(row[fallbackIndex]) ? row[fallbackIndex].Trim() : null;
        }

        int imported = 0, skipped = 0;
        var errors = new List<string>();
        var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = UtcTime.NowUtc();

        await using var tx = await db.BeginImmediateAsync(ct);
        for (var i = 1; i < records.Count; i++)
        {
            var row = records[i];
            if (row.All(string.IsNullOrWhiteSpace)) continue;

            var skuRaw = Col(row, "sku", 0);
            var genericName = Col(row, "generic_name", 1);
            var baseUnitRaw = Col(row, "base_unit", 2);
            var openingRaw = Col(row, "opening_qty", 3);
            var lowRaw = Col(row, "low_threshold", 4);
            var critRaw = Col(row, "critical_threshold", 5);
            if (skuRaw is null || genericName is null || baseUnitRaw is null || openingRaw is null || lowRaw is null || critRaw is null)
            { skipped++; errors.Add($"Line {i + 1}: expected at least 6 columns (sku,generic_name,base_unit,opening_qty,low_threshold,critical_threshold)."); continue; }

            var sku = skuRaw.ToUpperInvariant();
            if (!seenSkus.Add(sku) || await db.Medicines.AnyAsync(m => m.Sku == sku, ct)) { skipped++; errors.Add($"Line {i + 1}: duplicate SKU {sku}."); continue; }
            if (!CsvHelper.TryParseDecimal(openingRaw, out var openingQty)
                || !CsvHelper.TryParseDecimal(lowRaw, out var low)
                || !CsvHelper.TryParseDecimal(critRaw, out var crit))
            { skipped++; errors.Add($"Line {i + 1}: invalid numeric values."); continue; }

            var baseUnit = baseUnitRaw.ToUpperInvariant();
            if (!DomainConstants.ValidUnits.Contains(baseUnit) || crit < 0 || low <= crit)
            { skipped++; errors.Add($"Line {i + 1}: invalid unit or thresholds."); continue; }

            var priceRaw = Col(row, "unit_price", 6);
            var costRaw = Col(row, "unit_cost", 11);
            var packUnit = Col(row, "pack_unit", 12)?.ToUpperInvariant();
            var packSizeRaw = Col(row, "pack_size", 13);
            long? packSizeMilli = null;
            if (!string.IsNullOrWhiteSpace(packUnit) && CsvHelper.TryParseDecimal(packSizeRaw, out var ps) && ps > 0 && DomainConstants.ValidUnits.Contains(packUnit) && !string.Equals(packUnit, baseUnit, StringComparison.OrdinalIgnoreCase))
                packSizeMilli = ScaledMath.ToMilliUnits(ps);
            else
                packUnit = null;

            var openMilli = ScaledMath.ToMilliUnits(openingQty);
            var med = new Medicine
            {
                Id = Guid.NewGuid(),
                Sku = sku,
                GenericName = genericName,
                BrandName = Col(row, "brand_name", 7),
                Category = Col(row, "category", 8),
                StrengthForm = Col(row, "strength_form", 9),
                Manufacturer = Col(row, "manufacturer", 10),
                BaseUnit = baseUnit,
                PackUnit = packUnit,
                PackSizeMilli = packSizeMilli,
                CurrentQuantityMilli = openMilli,
                LowThresholdMilli = ScaledMath.ToMilliUnits(low),
                CriticalThresholdMilli = ScaledMath.ToMilliUnits(crit),
                UnitPriceMinor = priceRaw is not null && CsvHelper.TryParseDecimal(priceRaw, out var price) && price >= 0 ? ScaledMath.ToMinorUnits(price) : null,
                UnitCostMinor = costRaw is not null && CsvHelper.TryParseDecimal(costRaw, out var cost) && cost >= 0 ? ScaledMath.ToMinorUnits(cost) : null,
                IsActive = CsvHelper.ParseBool(Col(row, "is_active", 14), fallback: true),
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Medicines.Add(med);
            if (openMilli > 0)
            {
                db.StockTransactions.Add(new StockTransaction
                {
                    Id = Guid.NewGuid(),
                    MedicineId = med.Id,
                    TxType = "RESTOCK_IN",
                    QuantityDeltaMilli = openMilli,
                    BalanceAfterMilli = openMilli,
                    Reason = "Opening CSV balance",
                    CreatedAt = now
                });
            }
            imported++;
        }

        if (imported > 0)
        {
            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
                Action = "MEDICINES_CSV_IMPORTED",
                EntityType = "medicine_catalog",
                EntityId = Guid.Empty,
                DiffJson = JsonSerializer.Serialize(new { imported, skipped }),
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<CsvImportResult>.Success(new CsvImportResult(imported, skipped, errors));
    }

    public async Task<Result> DeleteMedicineAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var med = await db.Medicines.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (med is null) return Result.Failure("NOT_FOUND", "Medicine not found.");

        var hasRx = await db.PrescriptionItems.AsNoTracking().AnyAsync(p => p.MedicineId == id, ct);
        if (hasRx)
            return Result.Failure("HAS_HISTORY", "This medicine is referenced by prescriptions. Archive it instead.");

        var txs = await db.StockTransactions.Where(t => t.MedicineId == id).ToListAsync(ct);
        var hasNonOpeningHistory = txs.Any(t => t.TxType != "RESTOCK_IN") || txs.Count > 1;
        if (hasNonOpeningHistory)
            return Result.Failure("HAS_HISTORY", "This medicine has stock ledger history. Archive it instead.");

        if (txs.Count > 0)
            db.StockTransactions.RemoveRange(txs);

        db.Medicines.Remove(med);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> DeleteRestockAsync(Guid transactionId, CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var target = await db.StockTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (target is null) return Result.Failure("NOT_FOUND", "Stock transaction not found.");
        if (target.TxType != "RESTOCK_IN")
            return Result.Failure("INVALID_TYPE", "Only RESTOCK_IN entries can be deleted.");

        var med = await db.Medicines.FirstOrDefaultAsync(m => m.Id == target.MedicineId, ct);
        if (med is null) return Result.Failure("NOT_FOUND", "Medicine not found.");

        var remaining = (await db.StockTransactions
            .Where(t => t.MedicineId == med.Id && t.Id != target.Id)
            .ToListAsync(ct))
            .OrderBy(t => t.CreatedAt, StringComparer.Ordinal)
            .ThenByDescending(t => t.QuantityDeltaMilli > 0)
            .ThenBy(t => t.Id)
            .ToList();

        long running = 0;
        foreach (var row in remaining)
        {
            running += row.QuantityDeltaMilli;
            if (running < 0)
            {
                db.ChangeTracker.Clear();
                return Result.Failure("INSUFFICIENT_STOCK", "Deleting this stock-in would make stock balance negative. Adjust or write off stock instead.");
            }
            row.BalanceAfterMilli = running;
        }

        med.CurrentQuantityMilli = running;
        med.UpdatedAt = UtcTime.NowUtc();
        db.StockTransactions.Remove(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    private static string? ValidateMedicine(MedicineUpsertCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.Sku)) return "SKU is required.";
        if (string.IsNullOrWhiteSpace(cmd.GenericName)) return "Generic name is required.";
        if (!DomainConstants.ValidUnits.Contains(cmd.BaseUnit.ToUpperInvariant())) return "Invalid base unit.";
        if (cmd.CriticalThreshold < 0 || cmd.LowThreshold <= cmd.CriticalThreshold) return "Thresholds must satisfy 0 <= critical < low.";
        if (cmd.UnitCost < 0 || cmd.UnitPrice < 0) return "Cost and price must be non-negative.";
        var hasPackUnit = !string.IsNullOrWhiteSpace(cmd.PackUnit);
        if (hasPackUnit != cmd.PackSize.HasValue) return "Pack unit and pack size must both be set or both empty.";
        if (hasPackUnit && (cmd.PackSize <= 0 || string.Equals(cmd.PackUnit, cmd.BaseUnit, StringComparison.OrdinalIgnoreCase)))
            return "Invalid pack conversion.";
        return null;
    }
}
