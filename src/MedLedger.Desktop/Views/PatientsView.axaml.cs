using Avalonia.Controls;
using Avalonia.Interactivity;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class PatientsView : UserControl
{
    public PatientsView() => InitializeComponent();

    private void OnDobLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PatientsViewModel vm)
            vm.NormalizeDobInput();
    }
}
