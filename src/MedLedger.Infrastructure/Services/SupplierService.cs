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
