namespace MedLedger.Core.Ports;

public sealed record EmailMessage(
    string ToAddress,
    string Subject,
    string HtmlBody,
    string? AttachmentPath = null,
    string? AttachmentFileName = null);

public sealed record DispatchResult(
    string Status,
    string? ProviderMessageId = null,
    string? ClickToChatUrl = null,
    string? Error = null);

public interface IEmailSender
{
    Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default);
}

public sealed record WhatsAppMessage(
    string ToPhoneE164,
    string TemplateCode,
    string PlainTextBody,
    IReadOnlyList<string>? TemplateParameters = null);

public interface IWhatsAppDispatcher
{
    Task<DispatchResult> DispatchAsync(WhatsAppMessage message, CancellationToken ct = default);
}

public interface INotificationAdapterFactory
{
    Task<IEmailSender> CreateEmailSenderAsync(CancellationToken ct = default);
    Task<IWhatsAppDispatcher> CreateWhatsAppDispatcherAsync(CancellationToken ct = default);
}
