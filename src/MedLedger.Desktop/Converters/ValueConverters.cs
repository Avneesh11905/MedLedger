using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Media;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.Converters;

internal static class ConverterHelpers
{
    public static (string Bg, string Fg) ResolveStatusColors(object? value)
        => ThemeManager.ResolveStatusColors(value);

    public static decimal ParseFallback(object? parameter, decimal defaultValue)
        => parameter != null && decimal.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var fb)
            ? fb
            : defaultValue;
}

/// <summary>
/// Attached properties that keep status badge colors dynamically bound to the active Light/Dark theme.
/// </summary>
public static class StatusBadge
{
    private static readonly ConditionalWeakTable<Control, IDisposable> BgSubscriptions = new();
    private static readonly ConditionalWeakTable<Control, IDisposable> FgSubscriptions = new();

    public static readonly AttachedProperty<object?> BgProperty =
        AvaloniaProperty.RegisterAttached<Control, object?>("Bg", typeof(StatusBadge));

    public static readonly AttachedProperty<object?> FgProperty =
        AvaloniaProperty.RegisterAttached<Control, object?>("Fg", typeof(StatusBadge));

    static StatusBadge()
    {
        BgProperty.Changed.AddClassHandler<Control>(OnBgChanged);
        FgProperty.Changed.AddClassHandler<Control>(OnFgChanged);
    }

    public static object? GetBg(Control element) => element.GetValue(BgProperty);
    public static void SetBg(Control element, object? value) => element.SetValue(BgProperty, value);

    public static object? GetFg(Control element) => element.GetValue(FgProperty);
    public static void SetFg(Control element, object? value) => element.SetValue(FgProperty, value);

    private static void OnBgChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        var (bgKey, _) = ThemeManager.ResolveStatusResourceKeys(e.NewValue);
        ReplaceSubscription(BgSubscriptions, control, () =>
        {
            if (control is Border border)
                return border.Bind(Border.BackgroundProperty, control.GetResourceObservable(bgKey));
            if (control is TemplatedControl tc)
                return tc.Bind(TemplatedControl.BackgroundProperty, control.GetResourceObservable(bgKey));
            return null;
        });
    }

    private static void OnFgChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        var (_, fgKey) = ThemeManager.ResolveStatusResourceKeys(e.NewValue);
        ReplaceSubscription(FgSubscriptions, control, () =>
        {
            if (control is TextBlock tb)
                return tb.Bind(TextBlock.ForegroundProperty, control.GetResourceObservable(fgKey));
            if (control is TemplatedControl tc)
                return tc.Bind(TemplatedControl.ForegroundProperty, control.GetResourceObservable(fgKey));
            return null;
        });
    }

    private static void ReplaceSubscription(ConditionalWeakTable<Control, IDisposable> table, Control control, Func<IDisposable?> bind)
    {
        if (table.TryGetValue(control, out var existing))
        {
            existing.Dispose();
            table.Remove(control);
        }

        var sub = bind();
        if (sub is not null)
            table.Add(control, sub);
    }
}

public sealed class StatusBadgeBackgroundConverter : IValueConverter
{
    public static readonly StatusBadgeBackgroundConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => SolidColorBrush.Parse(ConverterHelpers.ResolveStatusColors(value).Bg);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusBadgeForegroundConverter : IValueConverter
{
    public static readonly StatusBadgeForegroundConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => SolidColorBrush.Parse(ConverterHelpers.ResolveStatusColors(value).Fg);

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
            null => ConverterHelpers.ParseFallback(parameter, 0m),
            _ => decimal.TryParse(value.ToString(), NumberStyles.Any, culture, out var parsed) ? parsed : ConverterHelpers.ParseFallback(parameter, 0m)
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            decimal d => d,
            int i => (decimal)i,
            _ => ConverterHelpers.ParseFallback(parameter, 0m)
        };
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
            _ => ConverterHelpers.ParseFallback(parameter, 1m)
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            decimal d => (int)Math.Round(d),
            int i => i,
            _ => (int)ConverterHelpers.ParseFallback(parameter, 1m)
        };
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

public sealed class YesNoConverter : IValueConverter
{
    public static readonly YesNoConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "Yes" : "No";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StockTierLabelConverter : IValueConverter
{
    public static readonly StockTierLabelConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (value?.ToString()?.ToUpperInvariant() ?? "") switch
        {
            "MOST" => "Most Used",
            "MODERATE" => "Occasional",
            "LEAST" => "Rare",
            "DORMANT" => "Not Used",
            var other => other
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class DisplayLabelConverter : IValueConverter
{
    public static readonly DisplayLabelConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var raw = value?.ToString()?.Trim() ?? "";
        return raw.ToUpperInvariant() switch
        {
            "IN_STOCK" or "IN STOCK" => "In Stock",
            "LOW_STOCK" or "LOW STOCK" => "Low Stock",
            "CRITICAL" => "Critical",
            "OUT_OF_STOCK" or "OUT OF STOCK" => "Out of Stock",
            "ACTIVE" => "Active",
            "ARCHIVED" => "Archived",
            "PAID" => "Paid",
            "UNPAID" => "Unpaid",
            "WAIVED" => "Waived",
            "SETTLED" => "Settled",
            "NEW" => "New",
            "SCHEDULED" => "Scheduled",
            "CONFIRMED" => "Confirmed",
            "CHECKED_IN" => "Checked In",
            "NO_SHOW" => "No Show",
            "CANCELLED" => "Cancelled",
            "COMPLETED" => "Completed",
            "DRAFT" => "Draft",
            "FINALIZED" => "Finalized",
            "SENT" => "Sent",
            "SENT_MANUAL" => "Sent Manually",
            "MOCK_SENT" => "Test Sent",
            "LINK_READY" => "Ready",
            "PENDING" => "Pending",
            "FAILED" => "Failed",
            "DEAD_LETTER" => "Failed",
            _ => raw
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LocalDateTimeConverter : IValueConverter
{
    public static readonly LocalDateTimeConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var raw = value?.ToString();
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        try
        {
            var local = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(raw), TimeZoneInfo.Local);
            return local.ToString(parameter?.ToString() ?? "dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture);
        }
        catch
        {
            return raw;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
