using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class ToastItem : ObservableObject
{
    public string Message { get; }
    public bool IsError { get; }
    public bool IsInfo => !IsError;
    [ObservableProperty] private string _copyLabel = "Copy";
    public IRelayCommand CopyCommand { get; }
    public IRelayCommand DismissCommand { get; }

    public ToastItem(string message, bool isError, Action<ToastItem> dismiss, Action<string>? copy = null)
    {
        Message = message;
        IsError = isError;
        DismissCommand = new RelayCommand(() => dismiss(this));
        CopyCommand = new RelayCommand(() =>
        {
            copy?.Invoke(Message);
            CopyLabel = "Copied";
            if (Avalonia.Application.Current is not null)
                DispatcherTimer.RunOnce(() => CopyLabel = "Copy", TimeSpan.FromSeconds(1.5));
        });
    }
}

public sealed partial class ToastHostViewModel : ObservableObject
{
    private const int MaxVisibleToasts = 4;
    private static readonly TimeSpan InfoDuration = TimeSpan.FromSeconds(4);

    public ObservableCollection<ToastItem> Items { get; } = [];
    public Action<string>? CopyHandler { get; set; }

    public void Show(string message, bool isError = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        void Add()
        {
            while (Items.Count >= MaxVisibleToasts)
                Items.RemoveAt(0);

            var item = new ToastItem(message.Trim(), isError, Dismiss, text => CopyHandler?.Invoke(text));
            Items.Add(item);

            // Keep error toasts pinned until the user dismisses or copies them.
            if (!isError)
                DispatcherTimer.RunOnce(() => Dismiss(item), InfoDuration);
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
