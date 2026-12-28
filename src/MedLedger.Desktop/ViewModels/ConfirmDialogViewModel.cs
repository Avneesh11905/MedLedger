using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MedLedger.Desktop.ViewModels;

public sealed record ConfirmRequest(
    string Title,
    string Message,
    string ConfirmLabel = "Confirm",
    string CancelLabel = "Keep / Cancel",
    bool IsDanger = true,
    string? ChoiceLabel = null,
    IReadOnlyList<string>? ChoiceOptions = null,
    string? DefaultChoice = null);

public sealed partial class ConfirmDialogViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _pending;
    private TaskCompletionSource<string?>? _pendingChoice;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _confirmLabel = "Confirm";
    [ObservableProperty] private string _cancelLabel = "Cancel";
    [ObservableProperty] private bool _isDanger = true;
    [ObservableProperty] private bool _hasChoice;
    [ObservableProperty] private string _choiceLabel = "";
    [ObservableProperty] private IReadOnlyList<string> _choiceOptions = [];
    [ObservableProperty] private string? _selectedChoice;

    public bool IsInfo => !IsDanger;

    partial void OnIsDangerChanged(bool value) => OnPropertyChanged(nameof(IsInfo));

    public Task<bool> ShowAsync(ConfirmRequest request)
    {
        CancelPending();
        ApplyRequest(request);
        HasChoice = false;
        ChoiceLabel = "";
        ChoiceOptions = [];
        SelectedChoice = null;
        IsOpen = true;

        _pending = new TaskCompletionSource<bool>();
        return _pending.Task;
    }

    public Task<string?> ShowChoiceAsync(ConfirmRequest request)
    {
        CancelPending();
        ApplyRequest(request);
        ChoiceOptions = request.ChoiceOptions ?? [];
        ChoiceLabel = request.ChoiceLabel ?? "Select option";
        SelectedChoice = request.DefaultChoice is not null && ChoiceOptions.Contains(request.DefaultChoice)
            ? request.DefaultChoice
            : ChoiceOptions.FirstOrDefault();
        HasChoice = ChoiceOptions.Count > 0;
        IsOpen = true;

        _pendingChoice = new TaskCompletionSource<string?>();
        return _pendingChoice.Task;
    }

    private void ApplyRequest(ConfirmRequest request)
    {
        Title = request.Title;
        Message = request.Message;
        ConfirmLabel = request.ConfirmLabel;
        CancelLabel = request.CancelLabel;
        IsDanger = request.IsDanger;
    }

    private void CancelPending()
    {
        _pending?.TrySetResult(false);
        _pending = null;
        _pendingChoice?.TrySetResult(null);
        _pendingChoice = null;
    }

    [RelayCommand]
    public void Confirm() => Resolve(true);

    [RelayCommand]
    public void Cancel() => Resolve(false);

    private void Resolve(bool result)
    {
        IsOpen = false;
        var tcs = _pending;
        var choiceTcs = _pendingChoice;
        _pending = null;
        _pendingChoice = null;
        tcs?.TrySetResult(result);
        choiceTcs?.TrySetResult(result ? SelectedChoice : null);
    }
}
