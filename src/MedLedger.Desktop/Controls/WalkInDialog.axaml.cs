using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class WalkInDialog : UserControl
{
    public WalkInDialog()
    {
        InitializeComponent();
        WalkInPatientPicker.AddHandler(PointerPressedEvent, OnPatientPickerPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnDobLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is WalkInDialogViewModel vm)
            vm.NormalizeDobInput();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is WalkInDialogViewModel vm)
            vm.Cancel();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnPatientPickerGotFocus(object? sender, GotFocusEventArgs e)
        => OpenDropDown(sender as AutoCompleteBox);

    private void OnPatientPickerPointerPressed(object? sender, PointerPressedEventArgs e)
        => OpenDropDown(sender as AutoCompleteBox);

    private static void OpenDropDown(AutoCompleteBox? box)
    {
        if (box is null || !box.IsEffectivelyEnabled)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (box.IsKeyboardFocusWithin && !box.IsDropDownOpen)
                box.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, true);
        });
    }
}
