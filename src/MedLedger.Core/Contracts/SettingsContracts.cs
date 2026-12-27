using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public interface ISettingsService
{
    Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default);
    Task<string> GetAsync(string key, string fallback = "", CancellationToken ct = default);
    Task SaveAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct = default);
    Task<Result> SendTestEmailAsync(string toEmail, CancellationToken ct = default);
    Task<Result<string>> SendTestWhatsAppAsync(string toPhoneE164, CancellationToken ct = default);
}
