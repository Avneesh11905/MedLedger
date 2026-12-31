using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class SupplierService(MedLedgerDbContext db) : ISupplierService
{
    public async Task<IReadOnlyList<SupplierSummary>> SearchAsync(string? query, bool includeInactive = false, CancellationToken ct = default)
    {
        var q = db.Suppliers.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(s => s.IsActive);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(s => s.Name.ToLower().Contains(term)
                          || (s.Phone != null && s.Phone.Contains(term))
                          || (s.GstNumber != null && s.GstNumber.ToLower().Contains(term)));
        }

        var suppliers = await q.OrderBy(s => s.Name).ToListAsync(ct);
        var ids = suppliers.Select(s => s.Id).ToList();

        var txs = await db.StockTransactions.AsNoTracking()
            .Where(t => t.TxType == "RESTOCK_IN" && t.SupplierId != null && ids.Contains(t.SupplierId.Value))
            .Select(t => new { SupplierId = t.SupplierId!.Value, t.PaymentStatus, t.TotalCostMinor })
            .ToListAsync(ct);

        var grouped = txs.GroupBy(t => t.SupplierId).ToDictionary(g => g.Key, g => g.ToList());
        return suppliers.Select(s =>
        {
            if (!grouped.TryGetValue(s.Id, out var list))
                return new SupplierSummary(s, 0, 0m, 0m);

            var paidMinor = list.Where(x => x.PaymentStatus == "PAID").Sum(x => x.TotalCostMinor ?? 0);
            var unpaidMinor = list.Where(x => x.PaymentStatus == "UNPAID").Sum(x => x.TotalCostMinor ?? 0);
            return new SupplierSummary(s, list.Count, ScaledMath.FromMinorUnits(paidMinor), ScaledMath.FromMinorUnits(unpaidMinor));
        }).ToList();
    }

    public async Task<Result<Supplier>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return s is null ? Result<Supplier>.Failure("NOT_FOUND", "Supplier not found.") : Result<Supplier>.Success(s);
    }

    public async Task<Result<Supplier>> CreateAsync(SupplierUpsertCommand cmd, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return Result<Supplier>.Failure("VALIDATION", "Supplier name is required.");

        var name = cmd.Name.Trim();
        var exists = await db.Suppliers.AsNoTracking().AnyAsync(s => s.Name.ToLower() == name.ToLower(), ct);
        if (exists)
            return Result<Supplier>.Failure("DUPLICATE", $"Supplier '{name}' already exists.");

        var now = UtcTime.NowUtc();
        var supplier = new Supplier
        {
            Id = Guid.NewGuid(),
            Name = name,
            Phone = string.IsNullOrWhiteSpace(cmd.Phone) ? null : cmd.Phone.Trim(),
            Address = string.IsNullOrWhiteSpace(cmd.Address) ? null : cmd.Address.Trim(),
            GstNumber = string.IsNullOrWhiteSpace(cmd.GstNumber) ? null : cmd.GstNumber.Trim().ToUpperInvariant(),
            Notes = string.IsNullOrWhiteSpace(cmd.Notes) ? null : cmd.Notes.Trim(),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        return Result<Supplier>.Success(supplier);
    }

    public async Task<Result<Supplier>> UpdateAsync(Guid id, SupplierUpsertCommand cmd, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return Result<Supplier>.Failure("VALIDATION", "Supplier name is required.");

        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null)
            return Result<Supplier>.Failure("NOT_FOUND", "Supplier not found.");

        var name = cmd.Name.Trim();
        var dup = await db.Suppliers.AsNoTracking().AnyAsync(s => s.Id != id && s.Name.ToLower() == name.ToLower(), ct);
        if (dup)
            return Result<Supplier>.Failure("DUPLICATE", $"Another supplier named '{name}' already exists.");

        supplier.Name = name;
        supplier.Phone = string.IsNullOrWhiteSpace(cmd.Phone) ? null : cmd.Phone.Trim();
        supplier.Address = string.IsNullOrWhiteSpace(cmd.Address) ? null : cmd.Address.Trim();
        supplier.GstNumber = string.IsNullOrWhiteSpace(cmd.GstNumber) ? null : cmd.GstNumber.Trim().ToUpperInvariant();
        supplier.Notes = string.IsNullOrWhiteSpace(cmd.Notes) ? null : cmd.Notes.Trim();
        supplier.UpdatedAt = UtcTime.NowUtc();

        // Keep snapshot labels in sync when renaming/updating a supplier directly.
        var linked = await db.StockTransactions.Where(t => t.SupplierId == id).ToListAsync(ct);
        foreach (var tx in linked)
        {
            tx.SupplierName = supplier.Name;
            tx.SupplierPhone = supplier.Phone;
        }

        await db.SaveChangesAsync(ct);
        return Result<Supplier>.Success(supplier);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null)
            return Result.Failure("NOT_FOUND", "Supplier not found.");
        supplier.IsActive = isActive;
        supplier.UpdatedAt = UtcTime.NowUtc();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<StockTransaction>> GetTransactionsAsync(Guid supplierId, bool onlyUnpaid = false, CancellationToken ct = default)
    {
        var q = db.StockTransactions.AsNoTracking()
            .Include(t => t.Medicine)
            .Where(t => t.TxType == "RESTOCK_IN" && t.SupplierId == supplierId);
        if (onlyUnpaid)
            q = q.Where(t => t.PaymentStatus == "UNPAID");
        return await q.OrderByDescending(t => t.CreatedAt).ToListAsync(ct);
    }

    public async Task<Result<int>> ExportSuppliersCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Result<int>.Failure("VALIDATION", "Destination file path is required.");

        var q = db.Suppliers.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(s => s.IsActive);
        var rows = await q.OrderBy(s => s.Name).ToListAsync(ct);

        string[] headers = ["name", "phone", "gst_number", "address", "notes", "is_active"];
        var dataRows = rows.Select(s => (IReadOnlyList<string?>)
        [
            s.Name, s.Phone, s.GstNumber, s.Address, s.Notes, s.IsActive ? "true" : "false"
        ]).ToList();

        if (ExcelHelper.IsExcelPath(filePath))
        {
            ExcelHelper.WriteWorkbook(
                filePath,
                "Suppliers",
                headers,
                dataRows,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "name" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "phone", "gst_number" });
            return Result<int>.Success(rows.Count);
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", headers));
        foreach (var r in dataRows)
            sb.AppendLine(string.Join(",", r.Select(CsvHelper.Escape)));

        await CsvHelper.WriteFileAsync(filePath, sb.ToString(), ct);
        return Result<int>.Success(rows.Count);
    }

    public async Task<Result<CsvImportResult>> ImportSuppliersCsvAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return Result<CsvImportResult>.Failure("NOT_FOUND", "File not found.");

        var records = ExcelHelper.ReadTabularFile(filePath);
        if (records.Count <= 1)
            return Result<CsvImportResult>.Failure("EMPTY_CSV", "Spreadsheet has no data rows.");

        var headers = CsvHelper.BuildHeaderMap(records[0]);
        if (!headers.ContainsKey("name"))
            return Result<CsvImportResult>.Failure("VALIDATION", "CSV header must include at least: name.");

        var existingNames = (await db.Suppliers.AsNoTracking()
            .Select(s => s.Name)
            .ToListAsync(ct))
            .Select(n => n.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

        int imported = 0, skipped = 0;
        var errors = new List<string>();
        var now = UtcTime.NowUtc();

        await using var tx = await db.BeginImmediateAsync(ct);
        for (var i = 1; i < records.Count; i++)
        {
            var row = records[i];
            if (row.All(string.IsNullOrWhiteSpace)) continue;

            var name = CsvHelper.Col(row, headers, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                skipped++;
                errors.Add($"Row {i + 1}: name is required.");
                continue;
            }
            if (!existingNames.Add(name.ToLowerInvariant()))
            {
                skipped++;
                errors.Add($"Row {i + 1}: duplicate supplier '{name}'.");
                continue;
            }

            db.Suppliers.Add(new Supplier
            {
                Id = Guid.NewGuid(),
                Name = name,
                Phone = CsvHelper.Col(row, headers, "phone"),
                GstNumber = CsvHelper.Col(row, headers, "gst_number")?.ToUpperInvariant(),
                Address = CsvHelper.Col(row, headers, "address"),
                Notes = CsvHelper.Col(row, headers, "notes"),
                IsActive = CsvHelper.ParseBool(CsvHelper.Col(row, headers, "is_active"), fallback: true),
                CreatedAt = now,
                UpdatedAt = now
            });
            imported++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<CsvImportResult>.Success(new CsvImportResult(imported, skipped, errors));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null)
            return Result.Failure("NOT_FOUND", "Supplier not found.");

        // stock_transactions.supplier_id is ON DELETE SET NULL; snapshot name/phone remain intact.
        db.Suppliers.Remove(supplier);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    internal static async Task<Supplier?> GetOrCreateAsync(MedLedgerDbContext db, string? name, string? phone, string nowUtc, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var trimmedName = name.Trim();
        var trimmedPhone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();

        var existing = await db.Suppliers.FirstOrDefaultAsync(s => s.Name.ToLower() == trimmedName.ToLower(), ct);
        if (existing is not null)
        {
            if (trimmedPhone is not null && string.IsNullOrWhiteSpace(existing.Phone))
            {
                existing.Phone = trimmedPhone;
                existing.UpdatedAt = nowUtc;
            }
            if (!existing.IsActive)
            {
                existing.IsActive = true;
                existing.UpdatedAt = nowUtc;
            }
            return existing;
        }

        var created = new Supplier
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            Phone = trimmedPhone,
            IsActive = true,
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };
        db.Suppliers.Add(created);
        return created;
    }
}
