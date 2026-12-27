using MedLedger.Desktop.Helpers;
using MedLedger.Desktop.ViewModels;
using MedLedger.SharedKernel;

namespace MedLedger.Tests;

public class DesktopHelpersAndVmTests
{
    [Theory]
    [InlineData("Once a day (1-0-0)", "5 days", 5)]
    [InlineData("Afternoon only (0-1-0)", "3 days", 3)]
    [InlineData("Night only (0-0-1)", "10 days", 10)]
    [InlineData("Morning & Night (1-0-1)", "5 days", 10)]
    [InlineData("3 times a day (1-1-1)", "7 days", 21)]
    [InlineData("Once a day (1-0-0)", "1 month", 30)]
    [InlineData("Once only (STAT)", "Once only", 1)]
    public void PrescriptionLineVm_Estimates_Tablet_Quantities(string freq, string duration, decimal expected)
    {
        var vm = new PrescriptionLineVm { Unit = "TABLET", Frequency = freq, Duration = duration };
        vm.RecalculateEstimatedQuantity();
        Assert.Equal(expected, vm.QuantityPrescribed);
        Assert.Equal(expected, vm.QuantityDispensed);
    }

    [Fact]
    public void PrescriptionLineVm_Estimates_Syrups_Drops_And_Injections_Correctly()
    {
        // ML syrup: dose * doses/day * days
        var syrupMl = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "ML",
            Dosage = "5 ml",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        syrupMl.SuppressAutoQty = false;
        syrupMl.RecalculateEstimatedQuantity();
        Assert.Equal(50m, syrupMl.QuantityPrescribed);
        Assert.Equal(50m, syrupMl.QuantityDispensed);

        // Decimal ml dose
        syrupMl.Dosage = "2.5 ml";
        syrupMl.Frequency = "Once a day (1-0-0)";
        syrupMl.Duration = "3 days";
        Assert.Equal(7.5m, syrupMl.QuantityPrescribed);

        // BOTTLE syrup must stay manual (do not multiply into 10 bottles!)
        var bottle = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "BOTTLE",
            Dosage = "10 ml",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        bottle.SuppressAutoQty = false;
        bottle.RecalculateEstimatedQuantity();
        Assert.Equal(1m, bottle.QuantityPrescribed);
        Assert.Equal(1m, bottle.QuantityDispensed);

        // Drops stocked in DROP
        var drops = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "DROP",
            Dosage = "2 drops",
            Frequency = "3 times a day (1-1-1)",
            Duration = "5 days",
            QuantityPrescribed = 1,
            QuantityDispensed = 1
        };
        drops.SuppressAutoQty = false;
        drops.RecalculateEstimatedQuantity();
        Assert.Equal(30m, drops.QuantityPrescribed);

        // Injection STAT ampoule/vial -> 1
        var injection = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "AMPOULE",
            Frequency = "Once only (STAT)",
            Duration = "Once only",
            QuantityPrescribed = 5,
            QuantityDispensed = 5
        };
        injection.SuppressAutoQty = false;
        injection.RecalculateEstimatedQuantity();
        Assert.Equal(1m, injection.QuantityPrescribed);
    }

    [Fact]
    public void PrescriptionLineVm_Preserves_Saved_And_Manually_Diverged_Quantities()
    {
        // SuppressAutoQty preserves saved values when loading
        var loaded = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            Unit = "TABLET",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 6,
            QuantityDispensed = 4
        };
        loaded.SuppressAutoQty = false;
        Assert.Equal(6m, loaded.QuantityPrescribed);
        Assert.Equal(4m, loaded.QuantityDispensed);

        // Manual divergence: updating duration changes Total Qty without overwriting Given Now
        loaded.Duration = "7 days";
        Assert.Equal(14m, loaded.QuantityPrescribed);
        Assert.Equal(4m, loaded.QuantityDispensed);

        // SOS / Ongoing leave existing quantities untouched
        loaded.Frequency = "As needed (SOS)";
        Assert.Equal(14m, loaded.QuantityPrescribed);
        loaded.Frequency = "Morning & Night (1-0-1)";
        loaded.Duration = "Ongoing";
        Assert.Equal(14m, loaded.QuantityPrescribed);
    }

    [Theory]
    [InlineData("CHECKED_IN", 30, null)]
    [InlineData("CANCELLED", 30, null)]
    [InlineData("NO_SHOW", 30, null)]
    [InlineData("SCHEDULED", 0, null)]
    [InlineData("SCHEDULED", -10, null)]
    [InlineData("SCHEDULED", 0.3, "OVERDUE 1m")]
    [InlineData("CONFIRMED", 15, "OVERDUE 15m")]
    [InlineData("SCHEDULED", 125, "OVERDUE 2h 5m")]
    [InlineData("CONFIRMED", 1440, "OVERDUE 1d+")]
    [InlineData("SCHEDULED", 4320, "OVERDUE 3d+")]
    public void AppointmentTiming_GetOverdueLabel_Formats_And_Filters_Statuses(string status, double minutesPastEnd, string? expected)
    {
        var endUtc = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var nowUtc = endUtc.AddMinutes(minutesPastEnd);
        var label = AppointmentTiming.GetOverdueLabel(status, UtcTime.FormatUtc(endUtc), nowUtc);
        Assert.Equal(expected, label);
    }

    [Fact]
    public void ClinicIconHelper_WriteIcoBytes_Writes_Valid_MultiSize_Header()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"medledger-ico-{Guid.NewGuid():N}.ico");
        try
        {
            var entries = new[]
            {
                (16, 16, new byte[] { 1, 2, 3 }),
                (256, 128, new byte[] { 4, 5, 6, 7 })
            };
            ClinicIconHelper.WriteIcoBytes(entries, tmp);

            var data = File.ReadAllBytes(tmp);
            Assert.Equal(6 + 32 + 3 + 4, data.Length);
            Assert.Equal(0, BitConverter.ToUInt16(data, 0)); // reserved
            Assert.Equal(1, BitConverter.ToUInt16(data, 2)); // ICO type
            Assert.Equal(2, BitConverter.ToUInt16(data, 4)); // image count

            // Entry 1: 16x16 at offset 38, length 3
            Assert.Equal(16, data[6]);
            Assert.Equal(16, data[7]);
            Assert.Equal(3u, BitConverter.ToUInt32(data, 6 + 8));
            Assert.Equal(38u, BitConverter.ToUInt32(data, 6 + 12));

            // Entry 2: 256 encoded as 0, height 128 at offset 41, length 4
            Assert.Equal(0, data[22]);
            Assert.Equal(128, data[23]);
            Assert.Equal(4u, BitConverter.ToUInt32(data, 22 + 8));
            Assert.Equal(41u, BitConverter.ToUInt32(data, 22 + 12));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
