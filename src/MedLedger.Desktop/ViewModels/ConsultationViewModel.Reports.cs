using CommunityToolkit.Mvvm.Input;
using MedLedger.Core.Entities;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.ViewModels;

public partial class ConsultationViewModel
{
    [RelayCommand]
    public async Task AddAddendumAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized || string.IsNullOrWhiteSpace(NewAddendumText)) return;
        var res = await _consultations.AddAddendumAsync(ConsultationId.Value, NewAddendumText.Trim());
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        NewAddendumText = "";
        var reloaded = await _consultations.GetByIdAsync(ConsultationId.Value);
        if (reloaded.IsSuccess) await PopulateFromConsultationAsync(reloaded.Value!);
        SetInfo("Addendum added.");
    }

    [RelayCommand]
    public async Task ReverseItemAsync(PrescriptionLineVm item)
    {
        if (!IsFinalized || !item.Id.HasValue || !item.CanReturnStock) return;
        var ok = await ConfirmAsync(
            "Return Medicine to Stock?",
            $"Return {item.QuantityDispensed:0.###} {item.Unit} of {item.MedicineName} back to clinic stock? You can undo this once if needed.",
            confirmLabel: "Return Stock",
            cancelLabel: "Cancel",
            isDanger: false);
        if (!ok) return;
        var res = await _inventory.ReverseDispensedStockAsync(item.Id.Value, "Dispensed in error");
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        if (ConsultationId.HasValue)
        {
            var reloaded = await _consultations.GetByIdAsync(ConsultationId.Value);
            if (reloaded.IsSuccess) await PopulateFromConsultationAsync(reloaded.Value!);
        }
        SetInfo($"Stock returned for {item.MedicineName}.");
    }

    [RelayCommand]
    public async Task UndoReturnItemAsync(PrescriptionLineVm item)
    {
        if (!IsFinalized || !item.Id.HasValue || !item.StockReturned) return;
        var ok = await ConfirmAsync(
            "Undo Stock Return?",
            $"Re-deduct {item.QuantityDispensed:0.###} {item.Unit} of {item.MedicineName} from clinic stock? Any later stock adjustments can be made in Medicine Stock.",
            confirmLabel: "Undo Return",
            cancelLabel: "Keep Returned",
            isDanger: true);
        if (!ok) return;
        var res = await _inventory.UndoReturnStockAsync(item.Id.Value, "Stock return undone by user");
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        if (ConsultationId.HasValue)
        {
            var reloaded = await _consultations.GetByIdAsync(ConsultationId.Value);
            if (reloaded.IsSuccess) await PopulateFromConsultationAsync(reloaded.Value!);
        }
        SetInfo($"Stock return undone for {item.MedicineName}.");
    }

    [RelayCommand]
    public async Task OpenExistingReportAsync(ClinicalReport report)
    {
        var abs = await _reports.GetAbsolutePathAsync(report.Id);
        if (!abs.IsSuccess) { SetError(abs.Error!.Message); return; }
        if (!File.Exists(abs.Value!)) { SetError($"PDF file not found: {abs.Value}"); return; }
        DesktopShell.OpenUrlOrFile(abs.Value!);
    }

    [RelayCommand]
    public async Task DeleteReportAsync(ClinicalReport report)
    {
        var ok = await ConfirmAsync(
            "Delete Saved Report?",
            $"Delete '{report.ReportCode}' ({report.PaperSize}) from saved report history and remove its PDF file from disk?",
            confirmLabel: "Delete",
            cancelLabel: "Keep");
        if (!ok) return;

        var res = await _reports.DeleteReportAsync(report.Id);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        Reports.Remove(report);
        SetInfo($"Deleted report {report.ReportCode}.");
    }

    [RelayCommand]
    public async Task PreviewReportAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized || PreviewRequested is null) return;
        var id = ConsultationId.Value;
        await PreviewRequested(new PdfPreviewRequest(
            "Patient Report Preview",
            SelectedPaperSize,
            paperSize => _reports.PreviewReportAsync(id, paperSize),
            async paperSize =>
            {
                SelectedPaperSize = paperSize;
                await GenerateAndOpenPdfAsync();
            },
            async paperSize =>
            {
                SelectedPaperSize = paperSize;
                await SavePdfCopyForPaperSizeAsync(paperSize);
            }));
    }

    [RelayCommand]
    public async Task PreviewInvoiceAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized || PreviewRequested is null) return;
        var id = ConsultationId.Value;
        await PreviewRequested(new PdfPreviewRequest(
            "Invoice Preview",
            SelectedPaperSize,
            paperSize => _reports.PreviewInvoiceAsync(id, paperSize),
            async paperSize =>
            {
                SelectedPaperSize = paperSize;
                await GenerateAndOpenInvoicePdfAsync();
            },
            async paperSize =>
            {
                SelectedPaperSize = paperSize;
                await SaveInvoicePdfAsAsync();
            }));
    }

    [RelayCommand]
    public async Task GenerateAndOpenInvoicePdfAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        var res = await _reports.GenerateInvoicePdfAsync(ConsultationId.Value, SelectedPaperSize);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        DesktopShell.OpenUrlOrFile(res.Value!);
        SetInfo($"Invoice created: {Path.GetFileName(res.Value!)} ({SelectedPaperSize}).");
    }

    [RelayCommand]
    public async Task SaveInvoicePdfAsAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        var dest = await _dialogs.PickSaveFileAsync("Save Invoice PDF", $"Invoice_{DateTime.Now:yyyyMMdd_HHmm}.pdf", "pdf", "PDF Files", "*.pdf");
        if (string.IsNullOrWhiteSpace(dest)) return;
        var res = await _reports.GenerateInvoicePdfAsync(ConsultationId.Value, SelectedPaperSize, dest);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        DesktopShell.OpenUrlOrFile(res.Value!);
        SetInfo($"Saved invoice PDF to {dest}");
    }

    [RelayCommand]
    public async Task GenerateAndOpenPdfAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        var res = await _reports.GeneratePdfAsync(ConsultationId.Value, SelectedPaperSize);
        if (!res.IsSuccess) { SetError(res.Error!.Message); return; }
        var abs = await _reports.GetAbsolutePathAsync(res.Value!.Id);
        if (abs.IsSuccess) DesktopShell.OpenUrlOrFile(abs.Value!);

        Reports.Clear();
        foreach (var r in await _reports.GetByConsultationAsync(ConsultationId.Value)) Reports.Add(r);
        SetInfo($"Opened report {res.Value.ReportCode} ({SelectedPaperSize}).");
    }

    [RelayCommand]
    public Task SavePdfCopyAsAsync()
        => SavePdfCopyForPaperSizeAsync(SelectedPaperSize);

    private async Task SavePdfCopyForPaperSizeAsync(string paperSize)
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        var targetReport = Reports.FirstOrDefault(r => string.Equals(r.PaperSize, paperSize, StringComparison.OrdinalIgnoreCase));
        if (targetReport == null)
        {
            var gen = await _reports.GeneratePdfAsync(ConsultationId.Value, paperSize);
            if (!gen.IsSuccess) { SetError(gen.Error!.Message); return; }
            targetReport = gen.Value!;
            Reports.Insert(0, targetReport);
        }

        var abs = await _reports.GetAbsolutePathAsync(targetReport.Id);
        if (!abs.IsSuccess) { SetError(abs.Error!.Message); return; }

        var dest = await _dialogs.PickSaveFileAsync("Save Patient Report PDF", $"{targetReport.ReportCode}.pdf", "pdf", "PDF Files", "*.pdf");
        if (string.IsNullOrWhiteSpace(dest)) return;
        File.Copy(abs.Value!, dest, overwrite: true);
        SetInfo($"Saved PDF copy to {dest}");
    }

    [RelayCommand]
    public async Task EmailLatestPdfAsync()
    {
        if (!ConsultationId.HasValue || !IsFinalized) return;
        if (string.IsNullOrWhiteSpace(EmailRecipient)) { SetError("Enter recipient email first."); return; }

        var targetReport = Reports.FirstOrDefault();
        if (targetReport == null)
        {
            var gen = await _reports.GeneratePdfAsync(ConsultationId.Value, SelectedPaperSize);
            if (!gen.IsSuccess) { SetError(gen.Error!.Message); return; }
            targetReport = gen.Value!;
            Reports.Insert(0, targetReport);
        }

        var send = await _reports.EmailPdfAsync(targetReport.Id, EmailRecipient.Trim());
        if (!send.IsSuccess) { SetError(send.Error!.Message); return; }
        SetInfo($"Report email status: {send.Value!.Status}.");
    }
}
