using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class TreatmentService(MedLedgerDbContext db) : ITreatmentService
{
    public async Task<IReadOnlyList<Treatment>> SearchAsync(string? query, bool includeInactive = false, CancellationToken ct = default)
    {
        var q = db.Treatments.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(t => t.IsActive);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(t => t.Name.ToLower().Contains(term));
        }
        return await q.OrderBy(t => t.Name).ToListAsync(ct);
    }

    public async Task<Result<Treatment>> CreateAsync(TreatmentUpsertCommand cmd, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return Result<Treatment>.Failure("VALIDATION", "Treatment name is required.");
        if (cmd.Fee < 0)
            return Result<Treatment>.Failure("VALIDATION", "Price cannot be negative.");

        var name = cmd.Name.Trim();
        var exists = await db.Treatments.AsNoTracking().AnyAsync(t => t.Name.ToLower() == name.ToLower(), ct);
        if (exists)
            return Result<Treatment>.Failure("DUPLICATE", $"Treatment '{name}' already exists.");

        var now = UtcTime.NowUtc();
        var treatment = new Treatment
        {
            Id = Guid.NewGuid(),
            Name = name,
            FeeMinor = ScaledMath.ToMinorUnits(Math.Round(cmd.Fee, 2)),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Treatments.Add(treatment);
        await db.SaveChangesAsync(ct);
        return Result<Treatment>.Success(treatment);
    }

    public async Task<Result<Treatment>> UpdateAsync(Guid id, TreatmentUpsertCommand cmd, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return Result<Treatment>.Failure("VALIDATION", "Treatment name is required.");
        if (cmd.Fee < 0)
            return Result<Treatment>.Failure("VALIDATION", "Price cannot be negative.");

        var treatment = await db.Treatments.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (treatment is null)
            return Result<Treatment>.Failure("NOT_FOUND", "Treatment not found.");

        var name = cmd.Name.Trim();
        var dup = await db.Treatments.AsNoTracking().AnyAsync(t => t.Id != id && t.Name.ToLower() == name.ToLower(), ct);
        if (dup)
            return Result<Treatment>.Failure("DUPLICATE", $"Another treatment named '{name}' already exists.");

        treatment.Name = name;
        treatment.FeeMinor = ScaledMath.ToMinorUnits(Math.Round(cmd.Fee, 2));
        treatment.UpdatedAt = UtcTime.NowUtc();
        await db.SaveChangesAsync(ct);
        return Result<Treatment>.Success(treatment);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var treatment = await db.Treatments.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (treatment is null)
            return Result.Failure("NOT_FOUND", "Treatment not found.");

        // Past consultation_treatments keep name_snapshot/fee_snapshot via ON DELETE SET NULL.
        db.Treatments.Remove(treatment);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
