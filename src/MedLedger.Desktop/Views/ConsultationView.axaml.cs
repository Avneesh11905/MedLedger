using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class ConsultationView : UserControl
{
    private ConsultationViewModel? _vm;

    public ConsultationView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        TreatmentPicker.ItemCommittedViaEnter += OnTreatmentCommittedViaEnter;
        TreatmentPicker.KeyDown += OnTreatmentPickerKeyDown;
        UseTemplateButton.Click += OnUseTemplateClick;
    }

    private void OnUseTemplateClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.IsDraft) return;

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };

        if (_vm.PrescriptionTemplates.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No saved templates yet", IsEnabled = false });
        }
        else
        {
            foreach (var tpl in _vm.PrescriptionTemplates)
            {
                var captured = tpl;
                var medWord = tpl.Medicines.Count == 1 ? "medicine" : "medicines";
                var item = new MenuItem { Header = $"{tpl.Name} ({tpl.Medicines.Count} {medWord})" };
                item.Click += (_, _) => _vm.ApplyPrescriptionTemplate(captured);
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new Separator());

        var saveItem = new MenuItem { Header = "Save Current Medicines as Template" };
        saveItem.Click += async (_, _) => await _vm.SaveCurrentAsTemplateAsync();
        menu.Items.Add(saveItem);

        if (_vm.PrescriptionTemplates.Count > 0)
        {
            var deleteRoot = new MenuItem { Header = "Delete Template" };
            foreach (var tpl in _vm.PrescriptionTemplates)
            {
                var captured = tpl;
                var delItem = new MenuItem { Header = tpl.Name };
                delItem.Click += async (_, _) => await _vm.DeletePrescriptionTemplateAsync(captured);
                deleteRoot.Items.Add(delItem);
            }
            menu.Items.Add(deleteRoot);
        }

        menu.ShowAt(UseTemplateButton);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
            _vm.FocusChiefComplaintRequested -= OnFocusChiefComplaintRequested;

        _vm = DataContext as ConsultationViewModel;

        if (_vm is not null)
            _vm.FocusChiefComplaintRequested += OnFocusChiefComplaintRequested;
    }

    private void OnFocusChiefComplaintRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ChiefComplaintBox.IsVisible && ChiefComplaintBox.IsEffectivelyEnabled)
                ChiefComplaintBox.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnTreatmentCommittedViaEnter(object item)
    {
        if (_vm is { IsDraft: true, SelectedCatalogTreatment: { Name: not "None" } })
            _vm.AddTreatment();
    }

    private void OnTreatmentPickerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm is { IsDraft: true, SelectedCatalogTreatment: { Name: not "None" } })
        {
            _vm.AddTreatment();
            e.Handled = true;
        }
    }
}
