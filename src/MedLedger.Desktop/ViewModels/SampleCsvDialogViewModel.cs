using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.ViewModels;

public sealed partial class SampleCsvDialogViewModel : ViewModelBase
{
    private readonly IFileDialogService _dialogs;
    private SampleCsvPreview? _current;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _title = "Excel Format Guide";
    [ObservableProperty] private string _copyHeadersLabel = "Copy Column Names";

    public ObservableCollection<SampleCsvColumn> Columns { get; } = [];
    public Action<string>? CopyHandler { get; set; }

    public SampleCsvDialogViewModel(IFileDialogService dialogs)
    {
        _dialogs = dialogs;
    }

    public void Show(SampleCsvPreview preview)
    {
        _current = preview;
        Title = preview.Title;
        CopyHeadersLabel = "Copy Column Names";

        Columns.Clear();
        foreach (var col in preview.Columns)
            Columns.Add(col);

        IsOpen = true;
    }

    [RelayCommand]
    public void CopyHeaders()
    {
        if (_current is null) return;
        CopyHandler?.Invoke(string.Join("\t", _current.Columns.Select(c => c.Name)));
        CopyHeadersLabel = "Copied!";
        if (Avalonia.Application.Current is not null)
            DispatcherTimer.RunOnce(() => CopyHeadersLabel = "Copy Column Names", TimeSpan.FromSeconds(1.5));
    }

    [RelayCommand]
    public async Task SaveTemplateAsync()
    {
        if (_current is null) return;
        await SampleCsvHelper.SaveTemplateAsync(_dialogs, _current, SetInfo, SetError);
    }

    [RelayCommand]
    public void Close() => IsOpen = false;
}
