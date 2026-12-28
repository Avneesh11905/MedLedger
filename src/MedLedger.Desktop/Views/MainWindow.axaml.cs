using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        PropertyChanged += OnWindowPropertyChanged;
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        UpdateWindowChromeState();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        var zoomMod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (!e.KeyModifiers.HasFlag(zoomMod) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;

        if (DataContext is not MainWindowViewModel vm)
            return;

        switch (e.Key)
        {
            case Key.OemPlus:
            case Key.Add:
                e.Handled = true;
                _ = vm.AdjustZoomAsync(MainWindowViewModel.ZoomStep);
                break;
            case Key.OemMinus:
            case Key.Subtract:
                e.Handled = true;
                _ = vm.AdjustZoomAsync(-MainWindowViewModel.ZoomStep);
                break;
            case Key.D0:
            case Key.NumPad0:
                e.Handled = true;
                _ = vm.ResetZoomAsync();
                break;
        }
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is null)
            return;

        if (e.Source is Visual visual && IsInsideInteractiveControl(visual))
            return;

        FocusManager.ClearFocus();
    }

    private static bool IsInsideInteractiveControl(Visual visual)
    {
        for (Visual? cur = visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (cur is TextBox
                or AutoCompleteBox
                or NumericUpDown
                or ComboBox
                or CalendarDatePicker
                or TimePicker
                or DatePicker
                or Button
                or CheckBox
                or ToggleButton
                or RadioButton
                or TabItem
                or ListBoxItem
                or ScrollBar
                or Slider)
            {
                return true;
            }
        }
        return false;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
            UpdateWindowChromeState();
    }

    private void UpdateWindowChromeState()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.IsVisible = !isMaximized;
        RestoreGlyph.IsVisible = isMaximized;
        ZoomHost.Margin = isMaximized ? OffScreenMargin : new Thickness(0);
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void OnCaptionButtonsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private bool _allowCloseAfterFlush;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowCloseAfterFlush && DataContext is MainWindowViewModel vm
            && ReferenceEquals(vm.CurrentView, vm.Consultation)
            && vm.Consultation.HasPendingAutoSave)
        {
            e.Cancel = true;
            await vm.Consultation.FlushPendingDraftAsync();
            _allowCloseAfterFlush = true;
            Close();
            return;
        }

        base.OnClosing(e);
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
