using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        PropertyChanged += OnWindowPropertyChanged;
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        UpdateWindowChromeState();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (HandleEscape(vm))
                e.Handled = true;
            return;
        }

        var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (!e.KeyModifiers.HasFlag(mod) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;

        switch (e.Key)
        {
            case Key.OemPlus:
            case Key.Add:
                e.Handled = true;
                _ = vm.AdjustZoomAsync(MainWindowViewModel.ZoomStep);
                break;
            case Key.OemMinus:
            case Key.Subtract:
                e.Handled = true;
                _ = vm.AdjustZoomAsync(-MainWindowViewModel.ZoomStep);
                break;
            case Key.D0:
            case Key.NumPad0:
                e.Handled = true;
                _ = vm.ResetZoomAsync();
                break;
            case Key.F:
                if (FocusSearchBox())
                    e.Handled = true;
                break;
            case Key.S:
                if (HandleSave(vm))
                    e.Handled = true;
                break;
        }
    }

    private bool FocusSearchBox()
    {
        var searchBox = this.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(tb => tb.IsVisible && tb.IsEffectivelyEnabled
                                  && tb.Watermark?.Contains("Search", StringComparison.OrdinalIgnoreCase) == true);

        if (searchBox is null)
            return false;

        searchBox.Focus();
        searchBox.SelectAll();
        return true;
    }

    private static bool HandleSave(MainWindowViewModel vm)
    {
        // Modal dialogs take priority over page editors.
        if (vm.BookAppointmentDialog.IsOpen) { vm.BookAppointmentDialog.SaveCommand.Execute(null); return true; }
        if (vm.MedicineEntryDialog.IsOpen) { vm.MedicineEntryDialog.SaveCommand.Execute(null); return true; }

        switch (vm.ActiveSection)
        {
            case "Settings":
                vm.Settings.SaveSettingsCommand.Execute(null);
                return true;
            case "Patients" when vm.Patients.IsEditorOpen:
                vm.Patients.SavePatientCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsEditorOpen:
                vm.Inventory.SaveMedicineCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsRestockOpen:
                vm.Inventory.ConfirmRestockCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsAdjustOpen:
                vm.Inventory.ConfirmAdjustCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsEditRestockOpen:
                vm.Inventory.SaveEditRestockCommand.Execute(null);
                return true;
            case "Suppliers" when vm.Suppliers.IsEditorOpen:
                vm.Suppliers.SaveSupplierCommand.Execute(null);
                return true;
            case "Treatments" when vm.Treatments.IsEditing:
                vm.Treatments.SaveEditCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    private static bool HandleEscape(MainWindowViewModel vm)
    {
        // Close topmost open modal dialog first (matches ZIndex order in MainWindow.axaml).
        if (vm.ConfirmDialog.IsOpen) { vm.ConfirmDialog.CancelCommand.Execute(null); return true; }
        if (vm.PdfPreview.IsOpen) { vm.PdfPreview.Close(); return true; }
        if (vm.SetupWizard.IsOpen) return false;
        if (vm.SampleCsvDialog.IsOpen) { vm.SampleCsvDialog.Close(); return true; }
        if (vm.MedicineEntryDialog.IsOpen) { vm.MedicineEntryDialog.CancelCommand.Execute(null); return true; }
        if (vm.BookAppointmentDialog.IsOpen) { vm.BookAppointmentDialog.CancelCommand.Execute(null); return true; }
        if (vm.WalkInDialog.IsOpen) { vm.WalkInDialog.CancelCommand.Execute(null); return true; }

        // Otherwise close any open inline editor panel on the active page.
        switch (vm.ActiveSection)
        {
            case "Patients" when vm.Patients.IsEditorOpen:
                vm.Patients.CancelEditorCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsEditorOpen:
                vm.Inventory.CancelEditorCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsRestockOpen:
                vm.Inventory.CloseRestockCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsAdjustOpen:
                vm.Inventory.CloseAdjustCommand.Execute(null);
                return true;
            case "Inventory" when vm.Inventory.IsEditRestockOpen:
                vm.Inventory.CancelEditRestockCommand.Execute(null);
                return true;
            case "Suppliers" when vm.Suppliers.IsEditorOpen:
                vm.Suppliers.CancelEditorCommand.Execute(null);
                return true;
            case "Treatments" when vm.Treatments.IsEditing:
                vm.Treatments.CancelEditCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is null)
            return;

        if (e.Source is Visual visual && IsInsideInteractiveControl(visual))
            return;

        FocusManager.ClearFocus();
    }

    private static bool IsInsideInteractiveControl(Visual visual)
    {
        for (Visual? cur = visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (cur is TextBox
                or AutoCompleteBox
                or NumericUpDown
                or ComboBox
                or CalendarDatePicker
                or TimePicker
                or DatePicker
                or Button
                or CheckBox
                or ToggleButton
                or RadioButton
                or TabItem
                or ListBoxItem
                or ScrollBar
                or Slider)
            {
                return true;
            }
        }
        return false;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
            UpdateWindowChromeState();
    }

    private void UpdateWindowChromeState()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.IsVisible = !isMaximized;
        RestoreGlyph.IsVisible = isMaximized;
        ZoomHost.Margin = isMaximized ? OffScreenMargin : new Thickness(0);
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void OnCaptionButtonsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private bool _allowCloseAfterFlush;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowCloseAfterFlush && DataContext is MainWindowViewModel vm)
        {
            var flushConsult = ReferenceEquals(vm.CurrentView, vm.Consultation) && vm.Consultation.HasPendingAutoSave;
            var flushSettings = ReferenceEquals(vm.CurrentView, vm.Settings) && vm.Settings.HasPendingAutoSave;
            if (flushConsult || flushSettings)
            {
                e.Cancel = true;
                if (flushConsult) await vm.Consultation.FlushPendingDraftAsync();
                if (flushSettings) await vm.Settings.FlushPendingSaveAsync();
                _allowCloseAfterFlush = true;
                Close();
                return;
            }
        }

        base.OnClosing(e);
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
