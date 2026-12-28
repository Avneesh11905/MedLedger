using Avalonia.Controls;
using Avalonia.Input;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class PdfPreviewDialog : UserControl
{
    public PdfPreviewDialog()
    {
        InitializeComponent();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is PdfPreviewDialogViewModel vm)
            vm.Close();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
