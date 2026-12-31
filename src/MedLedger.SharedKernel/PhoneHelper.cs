namespace MedLedger.SharedKernel;

public static class PhoneHelper
{
    private static readonly string[] KnownThreeDigitCodes =
        ["971", "966", "974", "965", "968", "973", "977", "880", "960", "961", "962", "964"];

    public static string InferCountryCode(string? clinicPhone)
    {
        if (string.IsNullOrWhiteSpace(clinicPhone))
            return "+91";

        var cleaned = new string(clinicPhone.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (!cleaned.StartsWith('+') || cleaned.Length < 11)
            return "+91";

        var digits = cleaned[1..];
        if (digits.StartsWith('1') || digits.StartsWith('7'))
            return "+" + digits[..1];

        if (digits.Length >= 3 && KnownThreeDigitCodes.Any(cc => digits.StartsWith(cc, StringComparison.Ordinal)))
            return "+" + digits[..3];

        // Typical 2-digit country codes (+91, +44, +65, +61, etc.).
        var ccLen = Math.Clamp(digits.Length - 10, 1, 3);
        return "+" + digits[..ccLen];
    }

    public static string Normalize(string? raw, string defaultCountryCode = "+91")
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var trimmed = raw.Trim();
        var startsWithPlus = trimmed.StartsWith('+');
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
            return trimmed;

        if (startsWithPlus)
            return "+" + digits;

        if (digits.StartsWith("00", StringComparison.Ordinal) && digits.Length > 10)
            return "+" + digits[2..];

        // Local trunk prefix (e.g. 09876543210 -> 9876543210)
        if (digits.Length == 11 && digits.StartsWith('0'))
            digits = digits[1..];

        if (digits.Length == 10)
        {
            var cc = string.IsNullOrWhiteSpace(defaultCountryCode) ? "+91" : defaultCountryCode.Trim();
            if (!cc.StartsWith('+')) cc = "+" + cc;
            return cc + digits;
        }

        return trimmed;
    }
}
