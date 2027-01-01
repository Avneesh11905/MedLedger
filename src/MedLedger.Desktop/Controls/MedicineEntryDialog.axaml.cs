using Avalonia.Controls;
using Avalonia.Input;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class MedicineEntryDialog : UserControl
{
    public MedicineEntryDialog()
    {
        InitializeComponent();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MedicineEntryDialogViewModel vm)
            vm.Cancel();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnCustomMedicineCommitted(string text)
    {
        if (DataContext is MedicineEntryDialogViewModel vm)
            vm.AddOrSelectCustomMedicine(text);
    }
}
