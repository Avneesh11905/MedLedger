using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class ToastItem : ObservableObject
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Message { get; }
    public bool IsError { get; }
    public bool IsInfo => !IsError;
    public IRelayCommand DismissCommand { get; }

    public ToastItem(string message, bool isError, Action<ToastItem> dismiss)
    {
        Message = message;
        IsError = isError;
        DismissCommand = new RelayCommand(() => dismiss(this));
    }
}

public sealed partial class ToastHostViewModel : ObservableObject
{
    private const int MaxVisibleToasts = 4;
    private static readonly TimeSpan InfoDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ErrorDuration = TimeSpan.FromSeconds(6);

    public ObservableCollection<ToastItem> Items { get; } = [];

    public void Show(string message, bool isError = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        void Add()
        {
            while (Items.Count >= MaxVisibleToasts)
                Items.RemoveAt(0);

            var item = new ToastItem(message.Trim(), isError, Dismiss);
            Items.Add(item);

            DispatcherTimer.RunOnce(
                () => Dismiss(item),
                isError ? ErrorDuration : InfoDuration);
        }

        if (Dispatcher.UIThread.CheckAccess())
            Add();
        else
            Dispatcher.UIThread.Post(Add);
    }

    public void Dismiss(ToastItem item)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Items.Remove(item);
        else
            Dispatcher.UIThread.Post(() => Items.Remove(item));
    }
}
