using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.ViewModels;

public partial class ConsultationViewModel
{
    private DateTime? ComputeFollowUpDate()
    {
        var today = DateTime.Today;
        return FollowUpMode switch
        {
            "Days" => today.AddDays(Math.Max(1, FollowUpAmount)),
            "Weeks" => today.AddDays(Math.Max(1, FollowUpAmount) * 7),
            "Months" => today.AddMonths(Math.Max(1, FollowUpAmount)),
            "Specific Date" => FollowUpDateValue,
            _ => null
        };
    }

    private void UpdateFollowUpPreview()
    {
        var dt = ComputeFollowUpDate();
        FollowUpPreviewText = dt.HasValue
            ? $"Next visit: {dt.Value:ddd, dd MMM yyyy}"
            : "No follow-up scheduled";
    }

    [RelayCommand]
    public void SetFollowUpQuick(string preset)
    {
        if (IsFinalized) return;
        switch (preset)
        {
            case "NONE": FollowUpMode = "None"; break;
            case "3D": FollowUpMode = "Days"; FollowUpAmount = 3; break;
            case "5D": FollowUpMode = "Days"; FollowUpAmount = 5; break;
            case "7D": FollowUpMode = "Days"; FollowUpAmount = 7; break;
            case "2W": FollowUpMode = "Weeks"; FollowUpAmount = 2; break;
            case "1M": FollowUpMode = "Months"; FollowUpAmount = 1; break;
            case "3M": FollowUpMode = "Months"; FollowUpAmount = 3; break;
        }
        UpdateFollowUpPreview();
    }

    private async Task LoadTreatmentsCatalogAsync()
    {
        var rawFee = await _settings.GetAsync(SettingsKeys.DefaultConsultationFee, "0");
        DefaultConsultationFee = decimal.TryParse(rawFee, out var f) ? f : 0m;
        var rawFuFee = await _settings.GetAsync(SettingsKeys.FollowUpConsultationFee, "");
        FollowUpConsultationFee = decimal.TryParse(rawFuFee, out var fuf) ? fuf : DefaultConsultationFee;

        CatalogTreatments.Clear();
        var noneOption = new ClinicTreatmentItem("None", 0m);
        CatalogTreatments.Add(noneOption);
        var rows = await _treatments.SearchAsync(null);
        foreach (var t in rows)
            CatalogTreatments.Add(new ClinicTreatmentItem(t.Name, ScaledMath.FromMinorUnits(t.FeeMinor), t.Id));
        SelectedCatalogTreatment = noneOption;
    }

    [RelayCommand]
    public void AddTreatment()
    {
        if (IsFinalized || SelectedCatalogTreatment == null || SelectedCatalogTreatment.Name == "None") return;
        SelectedTreatments.Add(SelectedCatalogTreatment);
        SelectedCatalogTreatment = CatalogTreatments.FirstOrDefault();
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }

    [RelayCommand]
    public void RemoveTreatment(ClinicTreatmentItem item)
    {
        if (IsFinalized) return;
        SelectedTreatments.Remove(item);
        RecalculateDiscountFromPercent();
        NotifyBillingTotals();
    }

    private static string NormalizeFrequency(string? raw) => (raw?.Trim() ?? "") switch
    {
        "" or "1-0-1" => "Morning & Night (1-0-1)",
        "1-0-0" or "OD" => "Once a day (1-0-0)",
        "1-1-1" or "TDS" => "3 times a day (1-1-1)",
        "0-1-0" => "Afternoon only (0-1-0)",
        "0-0-1" => "Night only (0-0-1)",
        "SOS" => "As needed (SOS)",
        "BD" => "Morning & Night (1-0-1)",
        var s => s
    };

    private static string NormalizeRoute(string? raw) => (raw?.Trim() ?? "") switch
    {
        "" or "Oral" => "Oral (by mouth)",
        "Topical" => "Apply on skin",
        "Inhaled" => "Inhaler",
        "IV" or "IM" => "Injection (IM/IV)",
        var s => s
    };

    [RelayCommand]
    public void SetTempUnit(string unit)
    {
        if (IsFinalized) return;
        var next = string.Equals(unit, "C", StringComparison.OrdinalIgnoreCase) ? "C" : "F";
        if (string.Equals(VitalTempUnit, next, StringComparison.OrdinalIgnoreCase)) return;

        // Convert an entered numeric reading automatically when toggling °F <-> °C.
        if (decimal.TryParse(VitalTemp.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val))
        {
            var converted = next == "C"
                ? (val - 32m) * 5m / 9m
                : (val * 9m / 5m) + 32m;
            VitalTemp = Math.Round(converted, 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        VitalTempUnit = next;
    }

    private void ParseVitals(string? raw)
    {
        VitalBp = VitalTemp = VitalPulse = VitalSpo2 = VitalWeight = "";
        VitalTempUnit = "F";
        if (string.IsNullOrWhiteSpace(raw)) return;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
            if (dict == null) return;
            VitalBp = dict.GetValueOrDefault("bp", "");
            VitalTemp = dict.GetValueOrDefault("temp", "");
            VitalTempUnit = string.Equals(dict.GetValueOrDefault("tempUnit", "F"), "C", StringComparison.OrdinalIgnoreCase) ? "C" : "F";
            VitalPulse = dict.GetValueOrDefault("pulse", "");
            VitalSpo2 = dict.GetValueOrDefault("spo2", "");
            VitalWeight = dict.GetValueOrDefault("weight", "");
        }
        catch
        {
            VitalBp = raw;
        }
    }

    private string? SerializeVitals()
    {
        var dict = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(VitalBp)) dict["bp"] = VitalBp.Trim();
        if (!string.IsNullOrWhiteSpace(VitalTemp))
        {
            dict["temp"] = VitalTemp.Trim();
            dict["tempUnit"] = IsTempCelsius ? "C" : "F";
        }
        if (!string.IsNullOrWhiteSpace(VitalPulse)) dict["pulse"] = VitalPulse.Trim();
        if (!string.IsNullOrWhiteSpace(VitalSpo2)) dict["spo2"] = VitalSpo2.Trim();
        if (!string.IsNullOrWhiteSpace(VitalWeight)) dict["weight"] = VitalWeight.Trim();
        return dict.Count == 0 ? null : JsonSerializer.Serialize(dict);
    }

    [RelayCommand]
    public void AddDiagnosisChip(string tag)
    {
        if (IsFinalized || string.IsNullOrWhiteSpace(tag)) return;
        if (string.IsNullOrWhiteSpace(DiagnosisSummary))
            DiagnosisSummary = tag;
        else if (!DiagnosisSummary.Contains(tag, StringComparison.OrdinalIgnoreCase))
            DiagnosisSummary = $"{DiagnosisSummary.Trim().TrimEnd(',')}, {tag}";
    }

    [RelayCommand]
    public async Task AddMedicineAsync()
    {
        if (IsFinalized) return;
        var hasStock = CatalogMedicines.Count > 0;
        var cur = ScaledMath.CurrencySymbol(CurrencyCode);
        var draft = new PrescriptionLineVm
        {
            MedicineId = null,
            MedicineName = "",
            Unit = "TABLET",
            DispensingSource = hasStock ? "IN_CLINIC" : "EXTERNAL_PHARMACY",
            QuantityPrescribed = 1,
            QuantityDispensed = hasStock ? 1 : 0,
            CurrencySymbol = cur,
            StockBadge = hasStock ? "Clinic Stock" : "Pharmacy"
        };
        draft.RecalculateEstimatedQuantity();

        if (MedicineEntryRequested != null)
        {
            var saved = await MedicineEntryRequested("Add Medicine", draft, false, CatalogMedicines, ExternalMedicineOptions, cur);
            if (saved == null) return;
            Items.Add(saved);

            if (!saved.IsInClinic && !string.IsNullOrWhiteSpace(saved.MedicineName)
                && !ExternalMedicineOptions.Any(x => string.Equals(x, saved.MedicineName, StringComparison.OrdinalIgnoreCase)))
            {
                ExternalMedicineOptions.Add(saved.MedicineName);
            }
        }
    }

    [RelayCommand]
    public async Task AddFromCatalogAsync()
    {
        if (IsFinalized) return;
        var m = SelectedCatalogMedicine;
        if (m == null && !string.IsNullOrWhiteSpace(MedicineSearchText))
        {
            var term = MedicineSearchText.Trim();
            m = CatalogMedicines.FirstOrDefault(x => string.Equals(x.Display, term, StringComparison.OrdinalIgnoreCase)
                                                  || string.Equals(x.GenericName, term, StringComparison.OrdinalIgnoreCase));
            if (m == null)
            {
                var matches = CatalogMedicines.Where(x => x.Display.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1) m = matches[0];
            }
        }
        if (m == null) { SetError("Select a medicine from the search list first."); return; }

        var outOfStock = m.StockStatus == StockStatus.OutOfStock;
        var draft = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            MedicineId = m.Id,
            MedicineName = m.GenericName,
            Unit = m.BaseUnit,
            DispensingSource = outOfStock ? "EXTERNAL_PHARMACY" : "IN_CLINIC",
            QuantityPrescribed = 1,
            QuantityDispensed = outOfStock ? 0 : 1,
            UnitPrice = m.UnitPrice,
            CurrencySymbol = ScaledMath.CurrencySymbol(CurrencyCode),
            StockBadge = $"{StockStatus.ToDisplayLabel(m.StockStatus)} • {m.BaseUnit}"
        };
        ApplyUnitDefaults(draft);
        draft.SuppressAutoQty = false;
        draft.RecalculateEstimatedQuantity();

        if (MedicineEntryRequested != null)
        {
            var saved = await MedicineEntryRequested("Add Medicine", draft, false, CatalogMedicines, ExternalMedicineOptions, ScaledMath.CurrencySymbol(CurrencyCode));
            if (saved == null) return;
            Items.Add(saved);
        }
        else
        {
            Items.Add(draft);
        }

        SelectedCatalogMedicine = null;
        MedicineSearchText = "";
    }

    internal static void ApplyUnitDefaults(PrescriptionLineVm vm)
    {
        switch (vm.Unit.ToUpperInvariant())
        {
            case "AMPOULE":
            case "VIAL":
                vm.Route = "Injection (IM/IV)";
                vm.Frequency = "Once only (STAT)";
                vm.Duration = "Once only";
                vm.Instructions = "Given in clinic";
                break;
            case "DROP":
                vm.Route = "Drops";
                vm.Dosage = "2 drops";
                break;
            case "TUBE":
                vm.Route = "Apply on skin";
                vm.Instructions = "Apply gently";
                break;
            case "ML":
                vm.Dosage = "5 ml";
                break;
        }
    }

    [RelayCommand]
    public async Task AddCustomExternalAsync()
    {
        if (IsFinalized || string.IsNullOrWhiteSpace(CustomMedicineName)) return;
        var name = CustomMedicineName.Trim();
        var draft = new PrescriptionLineVm
        {
            MedicineId = null,
            MedicineName = name,
            Unit = "TABLET",
            DispensingSource = "EXTERNAL_PHARMACY",
            QuantityPrescribed = 1,
            QuantityDispensed = 0,
            CurrencySymbol = ScaledMath.CurrencySymbol(CurrencyCode),
            StockBadge = "Pharmacy"
        };
        draft.RecalculateEstimatedQuantity();

        if (MedicineEntryRequested != null)
        {
            var saved = await MedicineEntryRequested("Add Outside Medicine", draft, false, CatalogMedicines, ExternalMedicineOptions, ScaledMath.CurrencySymbol(CurrencyCode));
            if (saved == null) return;
            Items.Add(saved);
        }
        else
        {
            Items.Add(draft);
        }

        if (!ExternalMedicineOptions.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
            ExternalMedicineOptions.Add(name);

        CustomMedicineName = "";
    }

    [RelayCommand]
    public async Task EditItemAsync(PrescriptionLineVm item)
    {
        if (IsFinalized || MedicineEntryRequested == null) return;
        var saved = await MedicineEntryRequested("Edit Medicine", item.Clone(), true, CatalogMedicines, ExternalMedicineOptions, ScaledMath.CurrencySymbol(CurrencyCode));
        if (saved == null) return;
        item.CopyFrom(saved);
        if (!saved.IsInClinic && !string.IsNullOrWhiteSpace(saved.MedicineName)
            && !ExternalMedicineOptions.Any(x => string.Equals(x, saved.MedicineName, StringComparison.OrdinalIgnoreCase)))
        {
            ExternalMedicineOptions.Add(saved.MedicineName);
        }
    }

    [RelayCommand]
    public void RemoveItem(PrescriptionLineVm item)
    {
        if (IsFinalized) return;
        Items.Remove(item);
    }
}
