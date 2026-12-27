using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MedLedger.Desktop.ViewModels;

public sealed record ConfirmRequest(
    string Title,
    string Message,
    string ConfirmLabel = "Confirm",
    string CancelLabel = "Keep / Cancel",
    bool IsDanger = true);

public sealed partial class ConfirmDialogViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _pending;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _confirmLabel = "Confirm";
    [ObservableProperty] private string _cancelLabel = "Cancel";
    [ObservableProperty] private bool _isDanger = true;

    public bool IsInfo => !IsDanger;

    partial void OnIsDangerChanged(bool value) => OnPropertyChanged(nameof(IsInfo));

    public Task<bool> ShowAsync(ConfirmRequest request)
    {
        _pending?.TrySetResult(false);
        Title = request.Title;
        Message = request.Message;
        ConfirmLabel = request.ConfirmLabel;
        CancelLabel = request.CancelLabel;
        IsDanger = request.IsDanger;
        IsOpen = true;

        _pending = new TaskCompletionSource<bool>();
        return _pending.Task;
    }

    [RelayCommand]
    public void Confirm() => Resolve(true);

    [RelayCommand]
    public void Cancel() => Resolve(false);

    private void Resolve(bool result)
    {
        IsOpen = false;
        var tcs = _pending;
        _pending = null;
        tcs?.TrySetResult(result);
    }
}
