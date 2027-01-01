using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace MedLedger.Desktop.Helpers;

public static class ThemeManager
{
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string SettingKey = "ui_theme";

    public static event EventHandler? ThemeChanged;

    public static bool IsDarkActive
        => Application.Current?.ActualThemeVariant == ThemeVariant.Dark
           || Application.Current?.RequestedThemeVariant == ThemeVariant.Dark;

    public static string Normalize(string? mode)
        => string.Equals(mode?.Trim(), Dark, StringComparison.OrdinalIgnoreCase) ? Dark : Light;

    public static void ApplyTheme(string? mode)
    {
        var app = Application.Current;
        if (app is null) return;

        var target = Normalize(mode) == Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (app.RequestedThemeVariant != target)
            app.RequestedThemeVariant = target;

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string CurrentMode => IsDarkActive ? Dark : Light;

    public static string Pick(string lightHex, string darkHex) => IsDarkActive ? darkHex : lightHex;

    public static IBrush ResolveBrush(Control? control, string resourceKey, string fallbackHex)
    {
        if (control is not null && control.TryFindResource(resourceKey, control.ActualThemeVariant, out var localRes) && localRes is IBrush localBrush)
            return localBrush;

        if (Application.Current is { } app && app.TryFindResource(resourceKey, app.ActualThemeVariant, out var appRes) && appRes is IBrush appBrush)
            return appBrush;

        return SolidColorBrush.Parse(fallbackHex);
    }

    public static Color ResolveColor(Control? control, string resourceKey, string fallbackHex)
        => ResolveBrush(control, resourceKey, fallbackHex) is ISolidColorBrush solid
            ? solid.Color
            : Color.Parse(fallbackHex);

    public static (string BgKey, string FgKey) ResolveStatusResourceKeys(object? value) => (value?.ToString()?.ToUpperInvariant() ?? "") switch
    {
        "IN_STOCK" or "IN STOCK" or "PAID" or "SETTLED" or "SENT" or "SENT_MANUAL" or "CHECKED_IN" or "MOCK_SENT" => ("MlStatusGreenBg", "MlStatusGreenFg"),
        "LOW_STOCK" or "LOW STOCK" or "SCHEDULED" or "LINK_READY" or "PENDING" or "DRAFT" => ("MlStatusYellowBg", "MlStatusYellowFg"),
        "CRITICAL" or "UNPAID" or "FAILED" => ("MlStatusOrangeBg", "MlStatusOrangeFg"),
        "OUT_OF_STOCK" or "OUT OF STOCK" or "CANCELLED" or "DEAD_LETTER" => ("MlStatusRedBg", "MlStatusRedFg"),
        "CONFIRMED" or "FINALIZED" or "MOST" or "NEW" or "EXTERNAL" or "OUTSIDE" => ("MlStatusBlueBg", "MlStatusBlueFg"),
        "IN_CLINIC" or "CLINIC" => ("MlPrimaryTintBg", "MlPrimaryTintFg"),
        "MODERATE" => ("MlStatusPurpleBg", "MlStatusPurpleFg"),
        _ => ("MlStatusNeutralBg", "MlStatusNeutralFg")
    };

    public static (string Bg, string Fg) ResolveStatusColors(object? value, bool isDark)
    {
        var key = value?.ToString()?.ToUpperInvariant() ?? "";
        if (isDark)
        {
            return key switch
            {
                "IN_STOCK" or "IN STOCK" or "PAID" or "SENT" or "SENT_MANUAL" or "CHECKED_IN" or "MOCK_SENT" => ("#052E16", "#4ADE80"),
                "LOW_STOCK" or "LOW STOCK" or "SCHEDULED" or "LINK_READY" or "PENDING" or "DRAFT" => ("#3B2B08", "#FDE047"),
                "CRITICAL" or "UNPAID" or "FAILED" => ("#431407", "#FDBA74"),
                "OUT_OF_STOCK" or "OUT OF STOCK" or "CANCELLED" or "DEAD_LETTER" => ("#3B1219", "#FCA5A5"),
                "CONFIRMED" or "FINALIZED" or "MOST" => ("#082F49", "#7DD3FC"),
                "MODERATE" => ("#2E1065", "#C4B5FD"),
                _ => ("#1E293B", "#CBD5E1")
            };
        }

        return key switch
        {
            "IN_STOCK" or "IN STOCK" or "PAID" or "SENT" or "SENT_MANUAL" or "CHECKED_IN" or "MOCK_SENT" => ("#DCFCE7", "#166534"),
            "LOW_STOCK" or "LOW STOCK" or "SCHEDULED" or "LINK_READY" or "PENDING" or "DRAFT" => ("#FEF9C3", "#854D0E"),
            "CRITICAL" or "UNPAID" or "FAILED" => ("#FFEDD5", "#9A3412"),
            "OUT_OF_STOCK" or "OUT OF STOCK" or "CANCELLED" or "DEAD_LETTER" => ("#FEE2E2", "#991B1B"),
            "CONFIRMED" or "FINALIZED" or "MOST" => ("#E0F2FE", "#075985"),
            "MODERATE" => ("#EDE9FE", "#5B21B6"),
            _ => ("#F1F5F9", "#475569")
        };
    }

    public static (string Bg, string Fg) ResolveStatusColors(object? value)
        => ResolveStatusColors(value, IsDarkActive);
}
