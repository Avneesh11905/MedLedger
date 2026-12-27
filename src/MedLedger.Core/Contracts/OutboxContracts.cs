using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public interface IOutboxService
{
    Task<PagedResult<NotificationOutbox>> GetOutboxAsync(string? status = null, string? channel = null, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<Result> MarkWhatsAppSentAsync(Guid outboxId, CancellationToken ct = default);
    Task<Result> RetryOutboxAsync(Guid outboxId, CancellationToken ct = default);
    Task<int> ProcessPendingAsync(CancellationToken ct = default);
}
