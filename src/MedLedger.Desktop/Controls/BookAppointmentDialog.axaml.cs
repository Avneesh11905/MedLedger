using Avalonia.Controls;
using Avalonia.Input;

namespace MedLedger.Desktop.Controls;

public partial class BookAppointmentDialog : UserControl
{
    public BookAppointmentDialog()
    {
        InitializeComponent();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is ViewModels.BookAppointmentDialogViewModel vm)
            vm.Cancel();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
