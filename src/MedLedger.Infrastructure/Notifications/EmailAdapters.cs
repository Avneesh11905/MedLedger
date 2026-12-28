using MailKit.Net.Smtp;
using MailKit.Security;
using MedLedger.Core.Ports;
using MedLedger.SharedKernel;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace MedLedger.Infrastructure.Notifications;

public sealed class MockEmailAdapter(ILogger<MockEmailAdapter> logger) : IEmailSender
{
    public Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogInformation("Mock email dispatched: subject={Subject}, hasAttachment={HasAttachment}", message.Subject, message.AttachmentPath is not null);
        return Task.FromResult(new DispatchResult("MOCK_SENT", $"mock-email-{Guid.NewGuid():N}"));
    }
}

public sealed class DisabledEmailAdapter : IEmailSender
{
    public Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default)
        => Task.FromResult(new DispatchResult("DISABLED", Error: "Email provider is disabled in Settings."));
}

public sealed class SmtpEmailAdapter(IReadOnlyDictionary<string, string> settings, ILogger<SmtpEmailAdapter> logger) : IEmailSender
{
    public async Task<DispatchResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var host = settings.GetValueOrDefault(SettingsKeys.SmtpHost, "");
        var portStr = settings.GetValueOrDefault(SettingsKeys.SmtpPort, "465");
        var secure = string.Equals(settings.GetValueOrDefault(SettingsKeys.SmtpSecure, "true"), "true", StringComparison.OrdinalIgnoreCase);
        var user = settings.GetValueOrDefault(SettingsKeys.SmtpUsername, "");
        var pass = settings.GetValueOrDefault(SettingsKeys.SmtpPassword, "");
        var fromName = settings.GetValueOrDefault(SettingsKeys.SmtpFromName, "MedLedger Clinic");
        var fromAddr = settings.GetValueOrDefault(SettingsKeys.SmtpFromAddress, "");
        var replyTo = settings.GetValueOrDefault(SettingsKeys.SmtpReplyTo, "");

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddr))
            return new DispatchResult("FAILED", Error: "SMTP host or from address is not configured.");

        var port = int.TryParse(portStr, out var p) ? p : 465;

        try
        {
            var mime = new MimeMessage();
            mime.From.Add(new MailboxAddress(fromName, fromAddr));
            mime.To.Add(MailboxAddress.Parse(message.ToAddress));
            if (!string.IsNullOrWhiteSpace(replyTo))
                mime.ReplyTo.Add(MailboxAddress.Parse(replyTo));
            mime.Subject = message.Subject;

            var builder = new BodyBuilder { HtmlBody = message.HtmlBody };
            if (!string.IsNullOrWhiteSpace(message.AttachmentPath) && File.Exists(message.AttachmentPath))
            {
                if (!string.IsNullOrWhiteSpace(message.AttachmentFileName))
                {
                    await using var stream = File.OpenRead(message.AttachmentPath);
                    await builder.Attachments.AddAsync(message.AttachmentFileName, stream, ct);
                }
                else
                {
                    await builder.Attachments.AddAsync(message.AttachmentPath, ct);
                }
            }

            mime.Body = builder.ToMessageBody();

            using var client = new SmtpClient();
            var socketOpts = secure ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
            await client.ConnectAsync(host, port, socketOpts, ct);
            if (!string.IsNullOrWhiteSpace(user))
                await client.AuthenticateAsync(user, pass, ct);
            var response = await client.SendAsync(mime, ct);
            await client.DisconnectAsync(true, ct);

            logger.LogInformation("SMTP email sent successfully.");
            return new DispatchResult("SENT", response);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SMTP email send failed.");
            return new DispatchResult("FAILED", Error: ex.Message);
        }
    }
}
