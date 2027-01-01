using CommunityToolkit.Mvvm.ComponentModel;

namespace MedLedger.Desktop.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    public event Action<string, bool>? NotificationRaised;
    public Func<ConfirmRequest, Task<bool>>? ConfirmationHandler { get; set; }
    public Func<ConfirmRequest, Task<string?>>? ChoiceConfirmationHandler { get; set; }

    protected Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Confirm", string cancelLabel = "Go Back", bool isDanger = true)
        => ConfirmationHandler is not null
            ? ConfirmationHandler(new ConfirmRequest(title, message, confirmLabel, cancelLabel, isDanger))
            : Task.FromResult(true);

    protected Task<string?> ConfirmChoiceAsync(
        string title,
        string message,
        string choiceLabel,
        IReadOnlyList<string> choices,
        string? defaultChoice = null,
        string confirmLabel = "Confirm",
        string cancelLabel = "Cancel",
        bool isDanger = false)
        => ChoiceConfirmationHandler is not null
            ? ChoiceConfirmationHandler(new ConfirmRequest(title, message, confirmLabel, cancelLabel, isDanger, choiceLabel, choices, defaultChoice))
            : Task.FromResult(defaultChoice ?? choices.FirstOrDefault());

    protected void SetInfo(string message) => NotificationRaised?.Invoke(message, false);

    protected void SetError(string message) => NotificationRaised?.Invoke(message, true);

    public void RefreshThemeBindings() => OnPropertyChanged(string.Empty);
}
