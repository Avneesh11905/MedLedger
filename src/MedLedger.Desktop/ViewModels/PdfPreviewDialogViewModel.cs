using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedLedger.Desktop.Helpers;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public sealed record PdfPreviewRequest(
    string Title,
    string InitialPaperSize,
    Func<string, Task<Result<IReadOnlyList<byte[]>>>> LoadPagesAsync,
    Func<string, Task> OpenOrPrintAsync,
    Func<string, Task> SaveAsAsync);

public sealed partial class PdfPreviewDialogViewModel : ViewModelBase
{
    private PdfPreviewRequest? _request;
    private bool _suppressReload;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _title = "PDF Preview";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private string _selectedPaperSize = "A4";

    public string[] PaperSizes { get; } = DomainConstants.ValidPaperSizes;
    public ObservableCollection<Bitmap> Pages { get; } = [];
    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnSelectedPaperSizeChanged(string value)
    {
        if (!_suppressReload && IsOpen && _request is not null)
            _ = ReloadPagesAsync(value);
    }

    public async Task ShowAsync(PdfPreviewRequest request)
    {
        _request = request;
        _suppressReload = true;
        SelectedPaperSize = request.InitialPaperSize;
        _suppressReload = false;

        Title = request.Title;
        ErrorText = "";
        Subtitle = "Rendering preview…";
        IsOpen = true;

        await ReloadPagesAsync(SelectedPaperSize);
    }

    private async Task ReloadPagesAsync(string paperSize)
    {
        if (_request is null) return;
        IsLoading = true;
        ErrorText = "";
        ClearPages();

        try
        {
            var res = await _request.LoadPagesAsync(paperSize);
            if (!res.IsSuccess)
            {
                ErrorText = res.Error?.Message ?? "Failed to render PDF preview.";
                Subtitle = "";
                return;
            }

            foreach (var png in res.Value!)
            {
                using var ms = new MemoryStream(png);
                Pages.Add(new Bitmap(ms));
            }

            Subtitle = $"{paperSize} • {Pages.Count} {(Pages.Count == 1 ? "page" : "pages")} (preview only — code assigned on save/print)";
        }
        catch (Exception ex)
        {
            ErrorText = FriendlyErrors.DescribeAndLog(ex, "creating the preview");
            Subtitle = "";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task OpenOrPrintAsync()
    {
        var req = _request;
        var paperSize = SelectedPaperSize;
        Close();
        if (req is not null)
            await req.OpenOrPrintAsync(paperSize);
    }

    [RelayCommand]
    public async Task SaveAsAsync()
    {
        var req = _request;
        var paperSize = SelectedPaperSize;
        Close();
        if (req is not null)
            await req.SaveAsAsync(paperSize);
    }

    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        _request = null;
        ClearPages();
    }

    private void ClearPages()
    {
        foreach (var bmp in Pages)
            bmp.Dispose();
        Pages.Clear();
    }
}
