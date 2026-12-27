using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Services;

public sealed class SettingsService(
    MedLedgerDbContext db,
    ISecretProtector protector,
    ILogger<SettingsService> logger) : ISettingsService
{
    public async Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        var rows = await db.ClinicSettings.AsNoTracking().ToListAsync(ct);
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in rows)
            dict[r.Key] = r.IsEncrypted ? protector.Unprotect(r.ValueText) : r.ValueText;

        dict.TryAdd(SettingsKeys.ClinicName, "MedLedger Clinic");
        dict.TryAdd(SettingsKeys.DoctorName, "Dr.");
        dict.TryAdd(SettingsKeys.CurrencyCode, DomainConstants.DefaultCurrency);
        dict.TryAdd(SettingsKeys.DefaultAppointmentDuration, DomainConstants.DefaultAppointmentDurationMinutes.ToString());
        dict.TryAdd(SettingsKeys.EmailProviderMode, "SMTP");
        dict.TryAdd(SettingsKeys.SmtpHost, "smtp.resend.com");
        dict.TryAdd(SettingsKeys.SmtpPort, "465");
        dict.TryAdd(SettingsKeys.SmtpSecure, "true");
        dict.TryAdd(SettingsKeys.SmtpUsername, "resend");
        dict.TryAdd(SettingsKeys.WaProviderMode, "WA_ME_LINK");
        dict.TryAdd(SettingsKeys.WaApiVersion, "v21.0");
        return dict;
    }

    public async Task<string> GetAsync(string key, string fallback = "", CancellationToken ct = default)
    {
        var row = await db.ClinicSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row is null) return fallback;
        var val = row.IsEncrypted ? protector.Unprotect(row.ValueText) : row.ValueText;
        return string.IsNullOrEmpty(val) ? fallback : val;
    }

    public async Task SaveAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        var now = UtcTime.NowUtc();
        var existing = await db.ClinicSettings.ToDictionaryAsync(s => s.Key, ct);
        var changedKeys = new List<string>();

        foreach (var (key, rawVal) in values)
        {
            var isSecret = SettingsKeys.EncryptedKeys.Contains(key) && protector.IsSupported;
            var storedVal = isSecret ? protector.Protect(rawVal) : rawVal;

            if (existing.TryGetValue(key, out var row))
            {
                if (row.ValueText != storedVal || row.IsEncrypted != isSecret)
                {
                    row.ValueText = storedVal;
                    row.IsEncrypted = isSecret;
                    row.UpdatedAt = now;
                    changedKeys.Add(key);
                }
            }
            else
            {
                db.ClinicSettings.Add(new ClinicSetting
                {
                    Key = key,
                    ValueText = storedVal,
                    IsEncrypted = isSecret,
                    UpdatedAt = now
                });
                changedKeys.Add(key);
            }
        }

        if (changedKeys.Count > 0)
        {
            var author = await CounterHelper.GetAuthorFallbackAsync(db, values.GetValueOrDefault(SettingsKeys.DoctorName), ct);
            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                AuthorName = author,
                Action = "SETTINGS_UPDATED",
                EntityType = "clinic_settings",
                EntityId = Guid.Empty,
                DiffJson = JsonSerializer.Serialize(new { changedKeys }),
                CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Settings updated: {Count} keys.", changedKeys.Count);
        }
    }

    public async Task<Result> SendTestEmailAsync(string toEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
            return Result.Failure("INVALID_EMAIL", "Recipient email is required.");
        var all = await GetAllAsync(ct);
        var mode = all.GetValueOrDefault(SettingsKeys.EmailProviderMode, "SMTP").ToUpperInvariant();
        if (mode == "DISABLED")
            return Result.Failure("EMAIL_DISABLED", "Email provider is disabled in Settings.");

        var loggerFactory = LoggerFactory.Create(b => { });
        IEmailSender sender = mode == "MOCK_LOG"
            ? new Notifications.MockEmailAdapter(loggerFactory.CreateLogger<Notifications.MockEmailAdapter>())
            : new Notifications.SmtpEmailAdapter(all, loggerFactory.CreateLogger<Notifications.SmtpEmailAdapter>());

        var res = await sender.SendAsync(new EmailMessage(
            toEmail.Trim(),
            "MedLedger — Test Email",
            "<p>Your MedLedger SMTP configuration is working.</p>"), ct);

        return res.Status is "SENT" or "MOCK_SENT"
            ? Result.Success()
            : Result.Failure("SEND_FAILED", res.Error ?? "Failed to send test email.");
    }

    public async Task<Result<string>> SendTestWhatsAppAsync(string toPhoneE164, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toPhoneE164))
            return Result<string>.Failure("INVALID_PHONE", "Phone number in E.164 format is required.");
        var all = await GetAllAsync(ct);
        var mode = all.GetValueOrDefault(SettingsKeys.WaProviderMode, "WA_ME_LINK").ToUpperInvariant();
        if (mode == "DISABLED")
            return Result<string>.Failure("WA_DISABLED", "WhatsApp provider is disabled in Settings.");

        var loggerFactory = LoggerFactory.Create(b => { });
        IWhatsAppDispatcher dispatcher = mode switch
        {
            "META_CLOUD_API" => new Notifications.MetaCloudApiAdapter(all, loggerFactory.CreateLogger<Notifications.MetaCloudApiAdapter>()),
            "MOCK_LOG" => new Notifications.MockWhatsAppAdapter(loggerFactory.CreateLogger<Notifications.MockWhatsAppAdapter>()),
            _ => new Notifications.WaMeLinkAdapter()
        };

        var res = await dispatcher.DispatchAsync(new WhatsAppMessage(
            toPhoneE164.Trim(),
            "APPT_BOOKED",
            "Hello! This is a test WhatsApp message from MedLedger.",
            ["Test", "MedLedger"]), ct);

        return res.Status is "SENT" or "MOCK_SENT" or "LINK_READY"
            ? Result<string>.Success(res.ClickToChatUrl ?? res.Status)
            : Result<string>.Failure("WA_FAILED", res.Error ?? "WhatsApp test failed.");
    }
}
