using Avalonia.Controls;
using Avalonia.Input;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class ConfirmDialog : UserControl
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is ConfirmDialogViewModel vm)
            vm.Cancel();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
