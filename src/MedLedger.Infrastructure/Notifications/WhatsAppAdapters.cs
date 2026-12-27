using System.Net.Http.Headers;
using System.Net.Http.Json;
using MedLedger.Core.Ports;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Notifications;

public sealed class WaMeLinkAdapter : IWhatsAppDispatcher
{
    public Task<DispatchResult> DispatchAsync(WhatsAppMessage message, CancellationToken ct = default)
    {
        var digits = new string(message.ToPhoneE164.Where(char.IsDigit).ToArray());
        var encoded = Uri.EscapeDataString(message.PlainTextBody);
        var url = $"https://wa.me/{digits}?text={encoded}";
        return Task.FromResult(new DispatchResult("LINK_READY", ClickToChatUrl: url));
    }
}

public sealed class MockWhatsAppAdapter(ILogger<MockWhatsAppAdapter> logger) : IWhatsAppDispatcher
{
    public Task<DispatchResult> DispatchAsync(WhatsAppMessage message, CancellationToken ct = default)
    {
        logger.LogInformation("Mock WhatsApp dispatched: template={Template}", message.TemplateCode);
        return Task.FromResult(new DispatchResult("MOCK_SENT", $"mock-wa-{Guid.NewGuid():N}"));
    }
}

public sealed class DisabledWhatsAppAdapter : IWhatsAppDispatcher
{
    public Task<DispatchResult> DispatchAsync(WhatsAppMessage message, CancellationToken ct = default)
        => Task.FromResult(new DispatchResult("DISABLED", Error: "WhatsApp provider is disabled in Settings."));
}

public sealed class MetaCloudApiAdapter(IReadOnlyDictionary<string, string> settings, ILogger<MetaCloudApiAdapter> logger) : IWhatsAppDispatcher
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<DispatchResult> DispatchAsync(WhatsAppMessage message, CancellationToken ct = default)
    {
        var phoneNumberId = settings.GetValueOrDefault(SettingsKeys.WaPhoneNumberId, "");
        var token = settings.GetValueOrDefault(SettingsKeys.WaAccessToken, "");
        var version = settings.GetValueOrDefault(SettingsKeys.WaApiVersion, "v21.0");
        if (string.IsNullOrWhiteSpace(phoneNumberId) || string.IsNullOrWhiteSpace(token))
            return new DispatchResult("FAILED", Error: "Meta WhatsApp credentials are not configured.");

        var templateKey = message.TemplateCode switch
        {
            "APPT_BOOKED" => SettingsKeys.WaTemplateBooked,
            "APPT_CONFIRMED" => SettingsKeys.WaTemplateConfirmed,
            "APPT_RESCHEDULED" => SettingsKeys.WaTemplateRescheduled,
            "APPT_CANCELLED" => SettingsKeys.WaTemplateCancelled,
            "APPT_REMINDER" => SettingsKeys.WaTemplateReminder,
            "REPORT_PDF" => SettingsKeys.WaTemplateReportPdf,
            _ => SettingsKeys.WaTemplateBooked
        };
        var templateName = settings.GetValueOrDefault(templateKey, message.TemplateCode.ToLowerInvariant());

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://graph.facebook.com/{version}/{phoneNumberId}/messages");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var digits = new string(message.ToPhoneE164.Where(char.IsDigit).ToArray());
            req.Content = JsonContent.Create(new
            {
                messaging_product = "whatsapp",
                to = digits,
                type = "template",
                template = new
                {
                    name = templateName,
                    language = new { code = "en" },
                    components = (message.TemplateParameters?.Count ?? 0) > 0
                        ? new[]
                        {
                            new
                            {
                                type = "body",
                                parameters = message.TemplateParameters!.Select(p => new { type = "text", text = p }).ToArray()
                            }
                        }
                        : Array.Empty<object>()
                }
            });

            var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("Meta WhatsApp send failed with status {StatusCode}", (int)resp.StatusCode);
                return new DispatchResult("FAILED", Error: $"HTTP {(int)resp.StatusCode}");
            }
            return new DispatchResult("SENT", body.Length > 80 ? body[..80] : body);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Meta WhatsApp send error.");
            return new DispatchResult("FAILED", Error: ex.Message);
        }
    }
}
