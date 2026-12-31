using Avalonia.Controls;
using Avalonia.Input;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class SampleCsvDialog : UserControl
{
    public SampleCsvDialog()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is SampleCsvDialogViewModel vm)
        {
            vm.CopyHandler = async text =>
            {
                try
                {
                    var cb = TopLevel.GetTopLevel(this)?.Clipboard;
                    if (cb is not null)
                        await cb.SetTextAsync(text);
                }
                catch { }
            };
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is SampleCsvDialogViewModel vm)
            vm.Close();
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
