using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class WalkInDialog : UserControl
{
    public WalkInDialog()
    {
        InitializeComponent();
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
}
