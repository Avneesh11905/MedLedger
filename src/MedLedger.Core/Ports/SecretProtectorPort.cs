namespace MedLedger.Core.Ports;

public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedText);
    bool IsSupported { get; }
}
