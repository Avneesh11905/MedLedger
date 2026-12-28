using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class InventoryView : UserControl
{
    public InventoryView()
    {
        InitializeComponent();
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
}
