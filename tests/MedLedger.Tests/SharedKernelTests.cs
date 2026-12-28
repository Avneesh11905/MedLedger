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
        Assert.Equal("2.5 ml", ScaledMath.FormatQuantity(2500, "ML"));
        Assert.Equal("₹125.50", ScaledMath.FormatMoney(12_550, "INR"));
        Assert.Equal("$10.00", ScaledMath.FormatMoney(1_000, "USD"));
        Assert.Equal("AED 5.00", ScaledMath.FormatMoney(500, "AED"));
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
    [InlineData("11-9-2005", "11-09-2005", false)]
    [InlineData("11.09.2005", "11-09-2005", false)]
    [InlineData("11 9 05", "11-09-2005", false)]
    [InlineData("2005-09-11", "11-09-2005", false)]
    [InlineData("11 Sep 2005", "11-09-2005", false)]
    [InlineData("11 September 2005", "11-09-2005", false)]
    [InlineData("11092005", "11-09-2005", false)]
    [InlineData("110905", "11-09-2005", false)]
    [InlineData("15/8/85", "15-08-1985", false)]
    [InlineData("21", "01-01-2005", true)]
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
}
