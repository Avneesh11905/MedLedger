using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record SupplierUpsertCommand(
    string Name,
    string? Phone,
    string? Address,
    string? GstNumber,
    string? Notes);

public sealed record SupplierSummary(
    Supplier Supplier,
    int RestockCount,
    decimal TotalPaid,
    decimal TotalUnpaid);

public interface ISupplierService
{
    Task<IReadOnlyList<SupplierSummary>> SearchAsync(string? query, bool includeInactive = false, CancellationToken ct = default);
    Task<Result<Supplier>> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Result<Supplier>> CreateAsync(SupplierUpsertCommand cmd, CancellationToken ct = default);
    Task<Result<Supplier>> UpdateAsync(Guid id, SupplierUpsertCommand cmd, CancellationToken ct = default);
    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<IReadOnlyList<StockTransaction>> GetTransactionsAsync(Guid supplierId, bool onlyUnpaid = false, CancellationToken ct = default);
}
