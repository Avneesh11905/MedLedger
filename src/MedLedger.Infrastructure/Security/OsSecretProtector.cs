using System.Security.Cryptography;
using System.Text;
using MedLedger.Core.Ports;

namespace MedLedger.Infrastructure.Security;

public sealed class OsSecretProtector : ISecretProtector
{
    private const string Prefix = "dpapi:";
    public bool IsSupported => OperatingSystem.IsWindows();

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        if (!OperatingSystem.IsWindows()) return plaintext;

        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedText)
    {
        if (string.IsNullOrEmpty(protectedText)) return string.Empty;
        if (!OperatingSystem.IsWindows() || !protectedText.StartsWith(Prefix, StringComparison.Ordinal))
            return protectedText;

        try
        {
            var raw = Convert.FromBase64String(protectedText[Prefix.Length..]);
            var plain = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }
}
