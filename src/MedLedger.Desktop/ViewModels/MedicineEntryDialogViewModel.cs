using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class MedicineEntryDialogViewModel : ObservableObject
{
    private TaskCompletionSource<PrescriptionLineVm?>? _pending;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _dialogTitle = "Add Medicine";
    [ObservableProperty] private string _saveButtonLabel = "Add Medicine";
    [ObservableProperty] private PrescriptionLineVm? _draft;
    [ObservableProperty] private string? _inlineError;

    public bool HasDraft => Draft != null;
    public bool IsTotalQtyHintVisible => Draft != null;
    public bool IsGivenNowEditable => Draft?.IsInClinic == true;

    partial void OnDraftChanged(PrescriptionLineVm? value)
    {
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(IsTotalQtyHintVisible));
        OnPropertyChanged(nameof(IsGivenNowEditable));
    }

    public Task<PrescriptionLineVm?> ShowAsync(string title, PrescriptionLineVm draft, bool isEditing)
    {
        _pending?.TrySetResult(null);
        if (Draft != null)
            Draft.PropertyChanged -= OnDraftPropertyChanged;

        DialogTitle = title;
        SaveButtonLabel = isEditing ? "Save Changes" : "Add Medicine";
        InlineError = null;
        Draft = draft;
        Draft.PropertyChanged += OnDraftPropertyChanged;
        IsOpen = true;

        _pending = new TaskCompletionSource<PrescriptionLineVm?>();
        return _pending.Task;
    }

    private void OnDraftPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PrescriptionLineVm.IsInClinic) or nameof(PrescriptionLineVm.DispensingSource))
            OnPropertyChanged(nameof(IsGivenNowEditable));
        if (e.PropertyName is nameof(PrescriptionLineVm.QuantityDispensed) or nameof(PrescriptionLineVm.QuantityPrescribed))
            InlineError = null;
    }

    [RelayCommand]
    public void Save()
    {
        if (Draft == null)
        {
            Cancel();
            return;
        }

        if (Draft.QuantityPrescribed <= 0)
        {
            InlineError = "Total Qty must be greater than 0. Check Dose, How often, and For how long.";
            return;
        }

        if (Draft.IsInClinic)
        {
            if (Draft.QuantityDispensed < 0)
            {
                InlineError = "Given Now cannot be negative.";
                return;
            }
            if (Draft.QuantityDispensed > Draft.QuantityPrescribed)
            {
                InlineError = $"Given Now ({Draft.QuantityDispensed:0.##}) cannot be more than Total Qty ({Draft.QuantityPrescribed:0.##}).";
                return;
            }
        }
        else
        {
            Draft.QuantityDispensed = 0;
        }

        Resolve(Draft);
    }

    [RelayCommand]
    public void Cancel() => Resolve(null);

    private void Resolve(PrescriptionLineVm? result)
    {
        if (Draft != null)
            Draft.PropertyChanged -= OnDraftPropertyChanged;

        IsOpen = false;
        var tcs = _pending;
        _pending = null;
        Draft = null;
        InlineError = null;
        tcs?.TrySetResult(result);
    }
}
