namespace MedLedger.SharedKernel;

/// <summary>
/// Exact scaled-integer arithmetic helpers matching our SQLite storage strategy:
/// - Quantities stored as milli-units (x1000)
/// - Money stored as minor units (x100)
/// </summary>
public static class ScaledMath
{
    public const long QuantityScale = 1000L;
    public const long MoneyScale = 100L;

    public static long ToMilliUnits(decimal quantity)
        => checked((long)Math.Round(quantity * QuantityScale, 0, MidpointRounding.AwayFromZero));

    public static decimal FromMilliUnits(long milliUnits)
        => milliUnits / (decimal)QuantityScale;

    public static long ToMinorUnits(decimal amount)
        => checked((long)Math.Round(amount * MoneyScale, 0, MidpointRounding.AwayFromZero));

    public static decimal FromMinorUnits(long minorUnits)
        => minorUnits / (decimal)MoneyScale;

    /// <summary>
    /// ROUND_HALF_UP((quantity_dispensed_milli * unit_price_minor) / 1000)
    /// </summary>
    public static long ComputeLineChargeMinor(long quantityDispensedMilli, long unitPriceMinor)
    {
        if (quantityDispensedMilli <= 0 || unitPriceMinor <= 0) return 0;
        var numerator = (decimal)quantityDispensedMilli * unitPriceMinor;
        return checked((long)Math.Round(numerator / QuantityScale, 0, MidpointRounding.AwayFromZero));
    }

    public static bool IsValidQuantityForUnit(string baseUnit, long quantityMilli)
    {
        if (quantityMilli < 0) return false;
        if (DomainConstants.ContinuousUnits.Contains(baseUnit)) return true;
        return quantityMilli % QuantityScale == 0;
    }

    public static string FormatQuantity(long milliUnits, string unit)
    {
        var value = FromMilliUnits(milliUnits);
        var formatted = value == Math.Truncate(value)
            ? value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var shortUnit = unit.ToUpperInvariant() switch
        {
            "TABLET" => value == 1 ? "tab" : "tabs",
            "CAPSULE" => value == 1 ? "cap" : "caps",
            "BOTTLE" => value == 1 ? "btl" : "btls",
            "AMPOULE" => value == 1 ? "amp" : "amps",
            "VIAL" => value == 1 ? "vial" : "vials",
            "STRIP" => value == 1 ? "strip" : "strips",
            "SACHET" => value == 1 ? "sachet" : "sachets",
            "TUBE" => value == 1 ? "tube" : "tubes",
            "BOX" => value == 1 ? "box" : "boxes",
            "DROP" => value == 1 ? "drop" : "drops",
            "ML" => "ml",
            "MG" => "mg",
            _ => value == 1 ? "unit" : "units"
        };
        return $"{formatted} {shortUnit}";
    }

    public static string CurrencySymbol(string currencyCode) => currencyCode.ToUpperInvariant() switch
    {
        "INR" => "₹",
        "USD" => "$",
        "EUR" => "€",
        "GBP" => "£",
        _ => currencyCode + " "
    };

    public static string FormatMoney(long minorUnits, string currencyCode)
        => $"{CurrencySymbol(currencyCode)}{FromMinorUnits(minorUnits).ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
}

public static class UtcTime
{
    public const string IsoUtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    public const string DateOnlyFormat = "yyyy-MM-dd";
    private const string LegacyDottedIsoUtcFormat = "yyyy-MM-dd'T'HH'.'mm'.'ss'Z'";

    public static string NowUtc() => DateTimeOffset.UtcNow.ToString(IsoUtcFormat, System.Globalization.CultureInfo.InvariantCulture);
    public static string FormatUtc(DateTimeOffset value) => value.ToUniversalTime().ToString(IsoUtcFormat, System.Globalization.CultureInfo.InvariantCulture);
    public static DateTimeOffset ParseUtc(string iso)
    {
        if (DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var parsed))
            return parsed;

        return DateTimeOffset.ParseExact(iso, LegacyDottedIsoUtcFormat,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal);
    }

    public static string ToLocalDateString(DateTimeOffset utc, TimeZoneInfo? tz = null)
        => TimeZoneInfo.ConvertTime(utc, tz ?? TimeZoneInfo.Local).ToString(DateOnlyFormat, System.Globalization.CultureInfo.InvariantCulture);

    public static (string StartUtc, string EndUtc) LocalDateRangeToUtc(DateOnly startLocal, DateOnly endLocal)
    {
        var tz = TimeZoneInfo.Local;
        var startDt = startLocal.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endDt = endLocal.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(startDt, tz);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(endDt, tz);
        return (startUtc.ToString(IsoUtcFormat, System.Globalization.CultureInfo.InvariantCulture),
                endUtc.ToString(IsoUtcFormat, System.Globalization.CultureInfo.InvariantCulture));
    }
}
