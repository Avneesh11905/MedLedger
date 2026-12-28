using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class InventoryView : UserControl
{
    public InventoryView()
    {
        InitializeComponent();
        foreach (var box in new[] { SupplierBoxNew, SupplierBoxRestock, SupplierBoxEdit })
            box.AddHandler(PointerPressedEvent, OnSupplierBoxPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnMedicineListTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not InventoryViewModel vm) return;
        for (var cur = e.Source as Avalonia.Visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (cur is ListBoxItem)
            {
                vm.ShowLedger();
                return;
            }
        }
    }

    private void OnSupplierBoxGotFocus(object? sender, GotFocusEventArgs e)
        => OpenDropDown(sender as AutoCompleteBox);

    private void OnSupplierBoxPointerPressed(object? sender, PointerPressedEventArgs e)
        => OpenDropDown(sender as AutoCompleteBox);

    private void OnSupplierDropDownToggleClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AutoCompleteBox box } || !box.IsEffectivelyEnabled)
            return;

        if (box.IsDropDownOpen)
        {
            box.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, false);
            return;
        }

        box.Focus();
        Dispatcher.UIThread.Post(() =>
            box.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, true));
    }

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
