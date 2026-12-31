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

    public async Task<Result<int>> ExportTreatmentsCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Result<int>.Failure("VALIDATION", "Destination file path is required.");

        var q = db.Treatments.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(t => t.IsActive);
        var rows = await q.OrderBy(t => t.Name).ToListAsync(ct);

        string[] headers = ["name", "fee", "is_active"];
        var dataRows = rows.Select(t => (IReadOnlyList<string?>)
        [
            t.Name, CsvHelper.FormatMoney(t.FeeMinor), t.IsActive ? "true" : "false"
        ]).ToList();

        if (ExcelHelper.IsExcelPath(filePath))
        {
            ExcelHelper.WriteWorkbook(
                filePath,
                "Treatments",
                headers,
                dataRows,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "name", "fee" });
            return Result<int>.Success(rows.Count);
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", headers));
        foreach (var r in dataRows)
            sb.AppendLine(string.Join(",", r.Select(CsvHelper.Escape)));

        await CsvHelper.WriteFileAsync(filePath, sb.ToString(), ct);
        return Result<int>.Success(rows.Count);
    }

    public async Task<Result<CsvImportResult>> ImportTreatmentsCsvAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return Result<CsvImportResult>.Failure("NOT_FOUND", "File not found.");

        var records = ExcelHelper.ReadTabularFile(filePath);
        if (records.Count <= 1)
            return Result<CsvImportResult>.Failure("EMPTY_CSV", "Spreadsheet has no data rows.");

        var headers = CsvHelper.BuildHeaderMap(records[0]);
        if (!headers.ContainsKey("name") || !headers.ContainsKey("fee"))
            return Result<CsvImportResult>.Failure("VALIDATION", "CSV header must include at least: name, fee.");

        var existingNames = (await db.Treatments.AsNoTracking()
            .Select(t => t.Name)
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
            var feeRaw = CsvHelper.Col(row, headers, "fee");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(feeRaw))
            {
                skipped++;
                errors.Add($"Row {i + 1}: name and fee are required.");
                continue;
            }
            if (!CsvHelper.TryParseDecimal(feeRaw, out var fee) || fee < 0)
            {
                skipped++;
                errors.Add($"Row {i + 1}: invalid fee '{feeRaw}'.");
                continue;
            }
            if (!existingNames.Add(name.ToLowerInvariant()))
            {
                skipped++;
                errors.Add($"Row {i + 1}: duplicate treatment '{name}'.");
                continue;
            }

            db.Treatments.Add(new Treatment
            {
                Id = Guid.NewGuid(),
                Name = name,
                FeeMinor = ScaledMath.ToMinorUnits(Math.Round(fee, 2)),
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
}
