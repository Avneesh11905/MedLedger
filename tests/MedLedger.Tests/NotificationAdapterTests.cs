using MedLedger.Core.Ports;
using MedLedger.Infrastructure.Notifications;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MedLedger.Tests;

public class NotificationAdapterTests
{
    [Fact]
    public async Task WaMeLinkAdapter_Builds_Sanitized_ClickToChat_Url()
    {
        var adapter = new WaMeLinkAdapter();
        var res = await adapter.DispatchAsync(new WhatsAppMessage("+91 98765-43210", "APPT_BOOKED", "Hello & welcome"));

        Assert.Equal("LINK_READY", res.Status);
        Assert.Equal("https://wa.me/919876543210?text=Hello%20%26%20welcome", res.ClickToChatUrl);
    }

    [Fact]
    public async Task Mock_And_Disabled_Adapters_Return_Expected_Statuses()
    {
        var mockEmail = new MockEmailAdapter(NullLogger<MockEmailAdapter>.Instance);
        var emailRes = await mockEmail.SendAsync(new EmailMessage("a@b.com", "Hi", "<p>Body</p>"));
        Assert.Equal("MOCK_SENT", emailRes.Status);
        Assert.NotNull(emailRes.ProviderMessageId);

        var disabledEmail = new DisabledEmailAdapter();
        Assert.Equal("DISABLED", (await disabledEmail.SendAsync(new EmailMessage("a@b.com", "Hi", "<p>Body</p>"))).Status);

        var mockWa = new MockWhatsAppAdapter(NullLogger<MockWhatsAppAdapter>.Instance);
        var waRes = await mockWa.DispatchAsync(new WhatsAppMessage("+919800000000", "APPT_BOOKED", "Hi"));
        Assert.Equal("MOCK_SENT", waRes.Status);
        Assert.NotNull(waRes.ProviderMessageId);

        var disabledWa = new DisabledWhatsAppAdapter();
        Assert.Equal("DISABLED", (await disabledWa.DispatchAsync(new WhatsAppMessage("+919800000000", "APPT_BOOKED", "Hi"))).Status);
    }

    [Fact]
    public async Task Smtp_And_Meta_Adapters_Fail_Gracefully_When_Unconfigured()
    {
        var smtp = new SmtpEmailAdapter(new Dictionary<string, string>(), NullLogger<SmtpEmailAdapter>.Instance);
        var smtpRes = await smtp.SendAsync(new EmailMessage("a@b.com", "Subj", "<p>Hi</p>"));
        Assert.Equal("FAILED", smtpRes.Status);
        Assert.Contains("SMTP", smtpRes.Error);

        var meta = new MetaCloudApiAdapter(new Dictionary<string, string>(), NullLogger<MetaCloudApiAdapter>.Instance);
        var metaRes = await meta.DispatchAsync(new WhatsAppMessage("+919800000000", "APPT_BOOKED", "Hi"));
        Assert.Equal("FAILED", metaRes.Status);
        Assert.Contains("Meta", metaRes.Error);
    }

    [Fact]
    public async Task NotificationAdapterFactory_Selects_Configured_Providers()
    {
        using var fx = new TestFixture();
        var factory = new NotificationAdapterFactory(fx.Settings, NullLoggerFactory.Instance);

        Assert.IsType<MockEmailAdapter>(await factory.CreateEmailSenderAsync());
        Assert.IsType<WaMeLinkAdapter>(await factory.CreateWhatsAppDispatcherAsync());

        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.EmailProviderMode] = "DISABLED",
            [SettingsKeys.WaProviderMode] = "MOCK_LOG"
        });
        Assert.IsType<DisabledEmailAdapter>(await factory.CreateEmailSenderAsync());
        Assert.IsType<MockWhatsAppAdapter>(await factory.CreateWhatsAppDispatcherAsync());

        await fx.Settings.SaveAsync(new Dictionary<string, string>
        {
            [SettingsKeys.EmailProviderMode] = "SMTP",
            [SettingsKeys.WaProviderMode] = "META_CLOUD_API"
        });
        Assert.IsType<SmtpEmailAdapter>(await factory.CreateEmailSenderAsync());
        Assert.IsType<MetaCloudApiAdapter>(await factory.CreateWhatsAppDispatcherAsync());
    }
}
