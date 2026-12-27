using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Services;

public sealed class OutboxService(
    MedLedgerDbContext db,
    INotificationAdapterFactory adapterFactory,
    IAppPaths paths,
    ILogger<OutboxService> logger) : IOutboxService
{
    private static readonly int[] BackoffMinutes = [1, 5, 15, 60, 360];

    public async Task<PagedResult<NotificationOutbox>> GetOutboxAsync(string? status = null, string? channel = null, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var q = db.NotificationOutbox.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(channel)) q = q.Where(x => x.Channel == channel);

        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.CreatedAt)
            .Skip((Math.Max(page, 1) - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return new PagedResult<NotificationOutbox>(items, Math.Max(page, 1), pageSize, total);
    }

    public async Task<Result> MarkWhatsAppSentAsync(Guid outboxId, CancellationToken ct = default)
    {
        var row = await db.NotificationOutbox.FirstOrDefaultAsync(x => x.Id == outboxId, ct);
        if (row is null) return Result.Failure("NOT_FOUND", "Outbox item not found.");
        if (row.Channel != "WHATSAPP") return Result.Failure("INVALID_CHANNEL", "Only WhatsApp rows can be marked sent manually.");
        var now = UtcTime.NowUtc();
        row.Status = "SENT_MANUAL";
        row.SentAt = now;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> RetryOutboxAsync(Guid outboxId, CancellationToken ct = default)
    {
        var row = await db.NotificationOutbox.FirstOrDefaultAsync(x => x.Id == outboxId, ct);
        if (row is null) return Result.Failure("NOT_FOUND", "Outbox item not found.");
        if (row.Status is not ("FAILED" or "DEAD_LETTER"))
            return Result.Failure("INVALID_STATUS", $"Cannot retry row in status {row.Status}.");

        var now = UtcTime.NowUtc();
        row.Status = "PENDING";
        row.AttemptCount = 0;
        row.NextAttemptAt = now;
        row.LastError = null;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await ProcessPendingAsync(ct);
        return Result.Success();
    }

    public async Task<int> ProcessPendingAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var nowIso = UtcTime.FormatUtc(now);
        var pending = await db.NotificationOutbox
            .Where(x => (x.Status == "PENDING" || x.Status == "FAILED") && (x.NextAttemptAt == null || string.Compare(x.NextAttemptAt, nowIso) <= 0))
            .OrderBy(x => x.CreatedAt)
            .Take(25)
            .ToListAsync(ct);

        var processed = 0;
        foreach (var row in pending)
        {
            DispatchResult res;
            if (row.Channel == "EMAIL")
            {
                var sender = await adapterFactory.CreateEmailSenderAsync(ct);
                var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(row.PayloadJson) ?? [];
                var attachmentPath = string.IsNullOrWhiteSpace(row.AttachmentLocalPath) ? null : paths.ResolveRelative(row.AttachmentLocalPath);
                res = await sender.SendAsync(new EmailMessage(
                    row.RecipientAddress ?? "",
                    payload.GetValueOrDefault("subject", "MedLedger"),
                    payload.GetValueOrDefault("htmlBody", ""),
                    attachmentPath,
                    payload.GetValueOrDefault("attachmentName")), ct);
            }
            else
            {
                var wa = await adapterFactory.CreateWhatsAppDispatcherAsync(ct);
                var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(row.PayloadJson) ?? [];
                res = await wa.DispatchAsync(new WhatsAppMessage(
                    row.RecipientAddress ?? "",
                    row.TemplateCode,
                    payload.GetValueOrDefault("body", "")), ct);
            }

            row.UpdatedAt = UtcTime.NowUtc();
            if (res.Status is "SENT" or "MOCK_SENT" or "LINK_READY" or "DISABLED")
            {
                row.Status = res.Status;
                row.ProviderMessageId = res.ProviderMessageId;
                row.SentAt = res.Status is "SENT" or "MOCK_SENT" ? UtcTime.NowUtc() : null;
                row.LastError = res.Status == "DISABLED" ? res.Error : null;
                if (!string.IsNullOrWhiteSpace(res.ClickToChatUrl))
                {
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(row.PayloadJson) ?? [];
                    dict["clickToChatUrl"] = res.ClickToChatUrl;
                    row.PayloadJson = JsonSerializer.Serialize(dict);
                }
                CleanupTempAttachment(row);
            }
            else
            {
                row.AttemptCount += 1;
                row.LastError = res.Error;
                if (row.AttemptCount > DomainConstants.MaxOutboxRetries)
                {
                    row.Status = "DEAD_LETTER";
                    row.NextAttemptAt = null;
                    CleanupTempAttachment(row);
                    logger.LogWarning("Outbox item {Id} moved to DEAD_LETTER.", row.Id);
                }
                else
                {
                    row.Status = "FAILED";
                    var delayMin = BackoffMinutes[Math.Min(row.AttemptCount - 1, BackoffMinutes.Length - 1)];
                    row.NextAttemptAt = UtcTime.FormatUtc(DateTimeOffset.UtcNow.AddMinutes(delayMin));
                }
            }
            processed++;
        }

        if (processed > 0)
            await db.SaveChangesAsync(ct);
        return processed;
    }

    private void CleanupTempAttachment(NotificationOutbox row)
    {
        if (row.TemplateCode != "ANALYTICS_REPORT" || string.IsNullOrWhiteSpace(row.AttachmentLocalPath))
            return;
        try
        {
            var full = paths.ResolveRelative(row.AttachmentLocalPath);
            if (File.Exists(full)) File.Delete(full);
        }
        catch { /* best-effort temp cleanup */ }
    }
}
