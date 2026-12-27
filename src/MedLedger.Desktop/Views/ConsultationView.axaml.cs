using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace MedLedger.Desktop.Views;

public partial class ConsultationView : UserControl
{
    public ConsultationView()
    {
        InitializeComponent();
        MedicinePickerBox.AddHandler(PointerPressedEvent, OnMedicinePickerPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnMedicinePickerGotFocus(object? sender, GotFocusEventArgs e)
        => OpenMedicineDropDown(sender as AutoCompleteBox);

    private void OnMedicinePickerPointerPressed(object? sender, PointerPressedEventArgs e)
        => OpenMedicineDropDown(sender as AutoCompleteBox);

    private static void OpenMedicineDropDown(AutoCompleteBox? box)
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
