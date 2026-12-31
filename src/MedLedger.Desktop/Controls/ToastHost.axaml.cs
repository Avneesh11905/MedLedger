using Avalonia.Controls;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Controls;

public partial class ToastHost : UserControl
{
    public ToastHost()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is ToastHostViewModel vm)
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
}
