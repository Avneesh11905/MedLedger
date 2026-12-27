using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record MedicineUpsertCommand(
    string Sku,
    string GenericName,
    string? BrandName,
    string? Category,
    string? StrengthForm,
    string? Manufacturer,
    decimal? UnitCost,
    decimal? UnitPrice,
    string BaseUnit,
    string? PackUnit,
    decimal? PackSize,
    decimal LowThreshold,
    decimal CriticalThreshold);

public sealed record RestockCommand(decimal Quantity, string InputUnit, string? BatchNumber, string? ExpiryDate, string? Reason);
public sealed record AdjustStockCommand(string TxType, decimal Quantity, string Reason);
public sealed record CsvImportResult(int ImportedCount, int SkippedCount, IReadOnlyList<string> Errors);

public interface IInventoryService
{
    Task<IReadOnlyList<Medicine>> SearchMedicinesAsync(string? query, string? statusFilter = null, bool includeInactive = false, CancellationToken ct = default);
    Task<Result<Medicine>> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Result<Medicine>> CreateAsync(MedicineUpsertCommand cmd, CancellationToken ct = default);
    Task<Result<Medicine>> UpdateAsync(Guid id, MedicineUpsertCommand cmd, CancellationToken ct = default);
    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<Result<StockTransaction>> RestockAsync(Guid id, RestockCommand cmd, CancellationToken ct = default);
    Task<Result<StockTransaction>> AdjustStockAsync(Guid id, AdjustStockCommand cmd, CancellationToken ct = default);
    Task<Result<StockTransaction>> ReverseDispensedStockAsync(Guid prescriptionItemId, string reason, string? authorName = null, CancellationToken ct = default);
    Task<Result<StockTransaction>> UndoReturnStockAsync(Guid prescriptionItemId, string reason, string? authorName = null, CancellationToken ct = default);
    Task<PagedResult<StockTransaction>> GetLedgerAsync(Guid medicineId, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<Result<CsvImportResult>> ImportMedicinesCsvAsync(string filePath, CancellationToken ct = default);
}
