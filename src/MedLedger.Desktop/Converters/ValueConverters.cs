using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace MedLedger.Desktop.Converters;

public sealed class StatusBadgeBackgroundConverter : IValueConverter
{
    public static readonly StatusBadgeBackgroundConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value?.ToString()?.ToUpperInvariant() ?? "";
        var hex = key switch
        {
            "IN_STOCK" or "IN STOCK" or "PAID" or "SENT" or "SENT_MANUAL" or "CHECKED_IN" or "MOCK_SENT" => "#DCFCE7",
            "LOW_STOCK" or "LOW STOCK" or "SCHEDULED" or "LINK_READY" or "PENDING" or "DRAFT" => "#FEF9C3",
            "CRITICAL" or "UNPAID" or "FAILED" => "#FFEDD5",
            "OUT_OF_STOCK" or "OUT OF STOCK" or "CANCELLED" or "DEAD_LETTER" => "#FEE2E2",
            "CONFIRMED" or "FINALIZED" or "MOST" => "#E0F2FE",
            "MODERATE" => "#EDE9FE",
            _ => "#F1F5F9"
        };
        return SolidColorBrush.Parse(hex);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusBadgeForegroundConverter : IValueConverter
{
    public static readonly StatusBadgeForegroundConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value?.ToString()?.ToUpperInvariant() ?? "";
        var hex = key switch
        {
            "IN_STOCK" or "IN STOCK" or "PAID" or "SENT" or "SENT_MANUAL" or "CHECKED_IN" or "MOCK_SENT" => "#166534",
            "LOW_STOCK" or "LOW STOCK" or "SCHEDULED" or "LINK_READY" or "PENDING" or "DRAFT" => "#854D0E",
            "CRITICAL" or "UNPAID" or "FAILED" => "#9A3412",
            "OUT_OF_STOCK" or "OUT OF STOCK" or "CANCELLED" or "DEAD_LETTER" => "#991B1B",
            "CONFIRMED" or "FINALIZED" or "MOST" => "#075985",
            "MODERATE" => "#5B21B6",
            _ => "#475569"
        };
        return SolidColorBrush.Parse(hex);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// Prevents Avalonia NumericUpDown from showing InvalidCastException when cleared to empty (null).
/// </summary>
public sealed class SafeDecimalConverter : IValueConverter
{
    public static readonly SafeDecimalConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            decimal d => (decimal?)d,
            int i => (decimal?)i,
            null => Fallback(parameter),
            _ => decimal.TryParse(value.ToString(), NumberStyles.Any, culture, out var parsed) ? parsed : Fallback(parameter)
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            decimal d => d,
            int i => (decimal)i,
            _ => Fallback(parameter)
        };

    private static decimal Fallback(object? parameter)
        => parameter != null && decimal.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var fb) ? fb : 0m;
}

/// <summary>
/// Prevents Avalonia NumericUpDown from showing InvalidCastException when bound to an int property and cleared.
/// </summary>
public sealed class SafeIntConverter : IValueConverter
{
    public static readonly SafeIntConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            int i => (decimal?)i,
            decimal d => (decimal?)d,
            _ => Fallback(parameter)
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            decimal d => (int)Math.Round(d),
            int i => i,
            _ => (int)Fallback(parameter)
        };

    private static decimal Fallback(object? parameter)
        => parameter != null && decimal.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var fb) ? fb : 1m;
}

public sealed class EmptyFallbackConverter : IValueConverter
{
    public static readonly EmptyFallbackConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString();
        return string.IsNullOrWhiteSpace(text) ? (parameter?.ToString() ?? "None") : text;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
