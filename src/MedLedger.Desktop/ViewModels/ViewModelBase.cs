using CommunityToolkit.Mvvm.ComponentModel;

namespace MedLedger.Desktop.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty] private bool _isBusy;

    public event Action<string, bool>? NotificationRaised;
    public Func<ConfirmRequest, Task<bool>>? ConfirmationHandler { get; set; }

    protected Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Confirm", string cancelLabel = "Go Back", bool isDanger = true)
        => ConfirmationHandler is not null
            ? ConfirmationHandler(new ConfirmRequest(title, message, confirmLabel, cancelLabel, isDanger))
            : Task.FromResult(true);

    protected void SetInfo(string message) => NotificationRaised?.Invoke(message, false);

    protected void SetError(string message) => NotificationRaised?.Invoke(message, true);
}
