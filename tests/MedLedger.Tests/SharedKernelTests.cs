using MedLedger.SharedKernel;
using Xunit;

namespace MedLedger.Tests;

public class SharedKernelTests
{
    [Fact]
    public void ScaledMath_Converts_MilliUnits_And_MinorUnits_Accurately()
    {
        Assert.Equal(12_500L, ScaledMath.ToMilliUnits(12.5m));
        Assert.Equal(12.5m, ScaledMath.FromMilliUnits(12_500L));
        Assert.Equal(1_235L, ScaledMath.ToMinorUnits(12.345m)); // AwayFromZero
        Assert.Equal(12.35m, ScaledMath.FromMinorUnits(1_235L));
    }

    [Fact]
    public void ScaledMath_ComputeLineChargeMinor_Rounds_Half_Up_And_Guards_NonPositive()
    {
        Assert.Equal(0L, ScaledMath.ComputeLineChargeMinor(0, 1000));
        Assert.Equal(0L, ScaledMath.ComputeLineChargeMinor(1000, -50));
        Assert.Equal(300L, ScaledMath.ComputeLineChargeMinor(1500, 200)); // 1.5 * 2.00 = 3.00
        Assert.Equal(1L, ScaledMath.ComputeLineChargeMinor(500, 1));     // 0.005 -> 0.01 (AwayFromZero)
    }

    [Theory]
    [InlineData("TABLET", 1000, true)]
    [InlineData("TABLET", 1500, false)]
    [InlineData("TABLET", -1000, false)]
    [InlineData("ML", 1250, true)]
    [InlineData("mg", 500, true)]
    [InlineData("ML", -1, false)]
    public void ScaledMath_IsValidQuantityForUnit_Enforces_Continuous_Vs_Countable(string unit, long qtyMilli, bool expected)
    {
        Assert.Equal(expected, ScaledMath.IsValidQuantityForUnit(unit, qtyMilli));
    }

    [Fact]
    public void ScaledMath_Formats_Quantities_And_Money()
    {
        Assert.Equal("1 tab", ScaledMath.FormatQuantity(1000, "TABLET"));
        Assert.Equal("3 tabs", ScaledMath.FormatQuantity(3000, "TABLET"));
        Assert.Equal("1 cap", ScaledMath.FormatQuantity(1000, "CAPSULE"));
        Assert.Equal("2 caps", ScaledMath.FormatQuantity(2000, "CAPSULE"));
        Assert.Equal("1 btl", ScaledMath.FormatQuantity(1000, "BOTTLE"));
        Assert.Equal("2 btls", ScaledMath.FormatQuantity(2000, "BOTTLE"));
        Assert.Equal("1 amp", ScaledMath.FormatQuantity(1000, "AMPOULE"));
        Assert.Equal("2 amps", ScaledMath.FormatQuantity(2000, "AMPOULE"));
        Assert.Equal("1 vial", ScaledMath.FormatQuantity(1000, "VIAL"));
        Assert.Equal("2 vials", ScaledMath.FormatQuantity(2000, "VIAL"));
        Assert.Equal("1 strip", ScaledMath.FormatQuantity(1000, "STRIP"));
        Assert.Equal("2 strips", ScaledMath.FormatQuantity(2000, "STRIP"));
        Assert.Equal("1 sachet", ScaledMath.FormatQuantity(1000, "SACHET"));
        Assert.Equal("2 sachets", ScaledMath.FormatQuantity(2000, "SACHET"));
        Assert.Equal("1 tube", ScaledMath.FormatQuantity(1000, "TUBE"));
        Assert.Equal("2 tubes", ScaledMath.FormatQuantity(2000, "TUBE"));
        Assert.Equal("1 box", ScaledMath.FormatQuantity(1000, "BOX"));
        Assert.Equal("2 boxes", ScaledMath.FormatQuantity(2000, "BOX"));
        Assert.Equal("1 drop", ScaledMath.FormatQuantity(1000, "DROP"));
        Assert.Equal("3 drops", ScaledMath.FormatQuantity(3000, "DROP"));
        Assert.Equal("2.5 ml", ScaledMath.FormatQuantity(2500, "ML"));
        Assert.Equal("500 mg", ScaledMath.FormatQuantity(500_000, "MG"));
        Assert.Equal("1 unit", ScaledMath.FormatQuantity(1000, "OTHER"));
        Assert.Equal("4 units", ScaledMath.FormatQuantity(4000, "OTHER"));
        Assert.Equal("₹125.50", ScaledMath.FormatMoney(12_550, "INR"));
        Assert.Equal("$10.00", ScaledMath.FormatMoney(1_000, "USD"));
        Assert.Equal("€7.25", ScaledMath.FormatMoney(725, "EUR"));
        Assert.Equal("£5.00", ScaledMath.FormatMoney(500, "GBP"));
        Assert.Equal("AED 5.00", ScaledMath.FormatMoney(500, "AED"));
    }

    [Theory]
    [InlineData(StockStatus.InStock, "IN STOCK")]
    [InlineData(StockStatus.LowStock, "LOW STOCK")]
    [InlineData(StockStatus.Critical, "CRITICAL")]
    [InlineData(StockStatus.OutOfStock, "OUT OF STOCK")]
    [InlineData("CUSTOM", "CUSTOM")]
    public void StockStatus_ToDisplayLabel_Maps_Known_And_Fallback(string status, string expected)
    {
        Assert.Equal(expected, StockStatus.ToDisplayLabel(status));
    }

    [Theory]
    [InlineData(0, 20_000, 5_000, StockStatus.OutOfStock)]
    [InlineData(-1_000, 20_000, 5_000, StockStatus.OutOfStock)]
    [InlineData(5_000, 20_000, 5_000, StockStatus.Critical)]
    [InlineData(4_000, 20_000, 5_000, StockStatus.Critical)]
    [InlineData(20_000, 20_000, 5_000, StockStatus.LowStock)]
    [InlineData(21_000, 20_000, 5_000, StockStatus.InStock)]
    public void StockStatus_Compute_Returns_Expected_Status(long qty, long low, long crit, string expected)
    {
        Assert.Equal(expected, StockStatus.Compute(qty, low, crit));
    }

    [Fact]
    public void UtcTime_RoundTrips_And_Estimates_Dob()
    {
        var dto = new DateTimeOffset(2026, 3, 15, 8, 30, 0, TimeSpan.FromHours(5.5));
        var iso = UtcTime.FormatUtc(dto);
        Assert.Equal("2026-03-15T03:00:00Z", iso);
        Assert.Equal(dto.ToUniversalTime(), UtcTime.ParseUtc(iso));

        var (startUtc, endUtc) = UtcTime.LocalDateRangeToUtc(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 1));
        Assert.Equal(TimeSpan.FromDays(1), UtcTime.ParseUtc(endUtc) - UtcTime.ParseUtc(startUtc));

        // Legacy dot-separated UTC timestamps produced by dot time-separator locales (e.g. Windows 10) still parse.
        var dotted = UtcTime.ParseUtc("2026-12-28T12.04.16Z");
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 12, 4, 16, TimeSpan.Zero), dotted);

        // Formatting must always use invariant colons/hyphens regardless of CurrentCulture.
        var prevCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var dotCulture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            dotCulture.DateTimeFormat.TimeSeparator = ".";
            dotCulture.DateTimeFormat.DateSeparator = "/";
            System.Globalization.CultureInfo.CurrentCulture = dotCulture;

            Assert.Equal("2026-03-15T03:00:00Z", UtcTime.FormatUtc(dto));
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", UtcTime.NowUtc());
            Assert.Equal("2026-03-15", UtcTime.ToLocalDateString(dto, TimeZoneInfo.Utc));
            var (s, e) = UtcTime.LocalDateRangeToUtc(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 1));
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", s);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", e);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = prevCulture;
        }
    }

    [Theory]
    [InlineData("11/9/05", "11-09-2005", false)]
    [InlineData("11 / 9 / 05", "11-09-2005", false)]
    [InlineData("11-9-2005", "11-09-2005", false)]
    [InlineData("11.09.2005", "11-09-2005", false)]
    [InlineData("11 9 05", "11-09-2005", false)]
    [InlineData("2005-09-11", "11-09-2005", false)]
    [InlineData("11 Sep 2005", "11-09-2005", false)]
    [InlineData("11 September 2005", "11-09-2005", false)]
    [InlineData("11092005", "11-09-2005", false)]
    [InlineData("110905", "11-09-2005", false)]
    [InlineData("15/8/85", "15-08-1985", false)]
    [InlineData("01/01/26", "01-01-2026", false)]
    [InlineData("01/01/27", "01-01-1927", false)]
    [InlineData("0", "01-01-2026", true)]
    [InlineData("21", "01-01-2005", true)]
    [InlineData("126", "01-01-1900", true)]
    public void FlexibleDateParser_Normalizes_Common_Formats_And_Age(string input, string expectedDisplay, bool expectedEstimated)
    {
        var today = new DateOnly(2026, 12, 27);
        Assert.True(FlexibleDateParser.TryParseDob(input, out var parsed, out var isEstimated, today));
        Assert.Equal(expectedDisplay, FlexibleDateParser.FormatDisplay(parsed));
        Assert.Equal(expectedEstimated, isEstimated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-date")]
    [InlineData("32/13/2005")]
    [InlineData("2099-01-01")]
    [InlineData("1850-05-05")]
    [InlineData("150")]
    public void FlexibleDateParser_Rejects_Invalid_Or_OutOfRange_Dates(string input)
    {
        var today = new DateOnly(2026, 12, 27);
        Assert.False(FlexibleDateParser.TryParseDob(input, out _, out _, today));
    }

    [Theory]
    [InlineData("+919876543210", "+91")]
    [InlineData("+14155551234", "+1")]
    [InlineData("+971501234567", "+971")]
    [InlineData("9876543210", "+91")]
    [InlineData("", "+91")]
    public void PhoneHelper_Infers_Country_Code_From_Clinic_Phone(string? clinicPhone, string expected)
    {
        Assert.Equal(expected, PhoneHelper.InferCountryCode(clinicPhone));
    }

    [Theory]
    [InlineData("9876543210", "+91", "+919876543210")]
    [InlineData("09876543210", "+91", "+919876543210")]
    [InlineData("98765 43210", "+91", "+919876543210")]
    [InlineData("415-555-1234", "+1", "+14155551234")]
    [InlineData("+44 7911 123456", "+91", "+447911123456")]
    [InlineData("00919876543210", "+1", "+919876543210")]
    [InlineData("", "+91", "")]
    public void PhoneHelper_Normalizes_Common_Formats(string raw, string defaultCc, string expected)
    {
        Assert.Equal(expected, PhoneHelper.Normalize(raw, defaultCc));
    }
}
