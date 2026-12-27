using MedLedger.Core.Contracts;
using MedLedger.Core.Ports;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Notifications;

public sealed class NotificationAdapterFactory(
    ISettingsService settingsService,
    ILoggerFactory loggerFactory) : INotificationAdapterFactory
{
    public async Task<IEmailSender> CreateEmailSenderAsync(CancellationToken ct = default)
    {
        var all = await settingsService.GetAllAsync(ct);
        var mode = all.GetValueOrDefault(SettingsKeys.EmailProviderMode, "SMTP").ToUpperInvariant();
        return mode switch
        {
            "MOCK_LOG" => new MockEmailAdapter(loggerFactory.CreateLogger<MockEmailAdapter>()),
            "DISABLED" => new DisabledEmailAdapter(),
            _ => new SmtpEmailAdapter(all, loggerFactory.CreateLogger<SmtpEmailAdapter>())
        };
    }

    public async Task<IWhatsAppDispatcher> CreateWhatsAppDispatcherAsync(CancellationToken ct = default)
    {
        var all = await settingsService.GetAllAsync(ct);
        var mode = all.GetValueOrDefault(SettingsKeys.WaProviderMode, "WA_ME_LINK").ToUpperInvariant();
        return mode switch
        {
            "META_CLOUD_API" => new MetaCloudApiAdapter(all, loggerFactory.CreateLogger<MetaCloudApiAdapter>()),
            "MOCK_LOG" => new MockWhatsAppAdapter(loggerFactory.CreateLogger<MockWhatsAppAdapter>()),
            "DISABLED" => new DisabledWhatsAppAdapter(),
            _ => new WaMeLinkAdapter()
        };
    }
}
