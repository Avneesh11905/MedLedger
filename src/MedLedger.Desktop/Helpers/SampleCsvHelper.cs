using MedLedger.Infrastructure.Services;

namespace MedLedger.Desktop.Helpers;

public sealed record SampleCsvColumn(string Name, bool IsRequired, string Example, string Note);

public sealed record SampleCsvPreview(
    string Title,
    string SheetName,
    string FileName,
    IReadOnlyList<SampleCsvColumn> Columns,
    IReadOnlySet<string>? TextColumns = null);

public static class SampleCsvHelper
{
    public static SampleCsvPreview PatientsPreview { get; } = new(
        "Patients Excel Format",
        "Patients",
        "Patients_Template.xlsx",
        [
            new("full_name", true, "Asha Sharma", "Patient's full name"),
            new("sex", true, "FEMALE", "MALE, FEMALE, or OTHER"),
            new("phone_e164", true, "+919876543210", "Phone number with country code"),
            new("patient_code", false, "", "Leave blank to auto-generate"),
            new("date_of_birth", false, "1990-05-12", "YYYY-MM-DD format"),
            new("is_dob_estimated", false, "false", "true or false"),
            new("blood_group", false, "B+", "e.g., A+, B+, O-"),
            new("alternate_phone", false, "", "Secondary phone number"),
            new("email", false, "asha@example.com", "Patient email address"),
            new("address", false, "MG Road", "Home address"),
            new("allergies", false, "None", "Known allergies"),
            new("chronic_conditions", false, "None", "Ongoing conditions"),
            new("medical_notes", false, "", "Extra clinical notes"),
            new("preferred_channel", false, "WHATSAPP", "WHATSAPP or NONE"),
            new("email_opt_in", false, "false", "true or false"),
            new("is_active", false, "true", "true or false")
        ],
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "patient_code", "date_of_birth", "phone_e164", "alternate_phone" });

    public static SampleCsvPreview MedicinesPreview { get; } = new(
        "Medicine Stock Excel Format",
        "Medicines",
        "Medicines_Template.xlsx",
        [
            new("sku", true, "MED-101", "Unique medicine code"),
            new("generic_name", true, "Paracetamol", "Generic medicine name"),
            new("base_unit", true, "TABLET", "TABLET, CAPSULE, ML, etc."),
            new("opening_qty", false, "100", "Starting stock quantity"),
            new("low_threshold", false, "20", "Low stock warning level"),
            new("critical_threshold", false, "5", "Critical stock warning level"),
            new("unit_price", false, "5.00", "Selling price per unit"),
            new("brand_name", false, "Crocin", "Brand name"),
            new("category", false, "Analgesic", "Medicine category"),
            new("strength_form", false, "500mg Tablet", "Strength and form"),
            new("manufacturer", false, "GSK", "Manufacturer name"),
            new("unit_cost", false, "2.50", "Purchase cost per unit"),
            new("pack_unit", false, "STRIP", "Optional pack unit"),
            new("pack_size", false, "10", "Units per pack"),
            new("is_active", false, "true", "true or false")
        ],
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sku" });

    public static SampleCsvPreview SuppliersPreview { get; } = new(
        "Suppliers Excel Format",
        "Suppliers",
        "Suppliers_Template.xlsx",
        [
            new("name", true, "Apollo Distributors", "Distributor or supplier name"),
            new("phone", false, "+919876543210", "Contact phone number"),
            new("gst_number", false, "27AABCU9603R1ZM", "Optional GST number"),
            new("address", false, "Station Road", "Supplier address"),
            new("notes", false, "Primary supplier", "Optional notes"),
            new("is_active", false, "true", "true or false")
        ],
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "phone", "gst_number" });

    public static SampleCsvPreview TreatmentsPreview { get; } = new(
        "Treatments Excel Format",
        "Treatments",
        "Treatments_Template.xlsx",
        [
            new("name", true, "Abhyanga", "Treatment or procedure name"),
            new("fee", true, "1200.00", "Price (number, no currency symbol)"),
            new("is_active", false, "true", "true or false")
        ]);

    public static async Task SaveTemplateAsync(
        IFileDialogService dialogs,
        SampleCsvPreview preview,
        Action<string> onInfo,
        Action<string> onError)
    {
        var path = await dialogs.PickSaveFileAsync("Save Excel Template", preview.FileName, "xlsx", "Excel Files", "*.xlsx");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var headers = preview.Columns.Select(c => c.Name).ToList();
            var exampleRow = preview.Columns.Select(c => (string?)c.Example).ToList();
            var required = preview.Columns.Where(c => c.IsRequired).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

            await Task.Run(() => ExcelHelper.WriteWorkbook(path, preview.SheetName, headers, [exampleRow], required, preview.TextColumns));
            onInfo($"Excel template saved to {Path.GetFileName(path)}.");
        }
        catch (Exception ex)
        {
            onError(FriendlyErrors.DescribeAndLog(ex, "saving the Excel template"));
        }
    }
}
