using System.Globalization;
using Avalonia.Media;
using MedLedger.Core.Contracts;
using MedLedger.Desktop.Converters;
using MedLedger.Desktop.Helpers;
using MedLedger.Desktop.ViewModels;

namespace MedLedger.Tests;

public class DesktopViewModelsAndConvertersTests
{
    private sealed class NoOpFileDialogService : IFileDialogService
    {
        public Task<string?> PickOpenFileAsync(string title, string filterName, params string[] extensions) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExt, string filterName, params string[] extensions) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("IN_STOCK", "#DCFCE7", "#166534")]
    [InlineData("PAID", "#DCFCE7", "#166534")]
    [InlineData("LOW_STOCK", "#FEF9C3", "#854D0E")]
    [InlineData("SCHEDULED", "#FEF9C3", "#854D0E")]
    [InlineData("CRITICAL", "#FFEDD5", "#9A3412")]
    [InlineData("UNPAID", "#FFEDD5", "#9A3412")]
    [InlineData("OUT_OF_STOCK", "#FEE2E2", "#991B1B")]
    [InlineData("DEAD_LETTER", "#FEE2E2", "#991B1B")]
    [InlineData("CONFIRMED", "#E0F2FE", "#075985")]
    [InlineData("MODERATE", "#EDE9FE", "#5B21B6")]
    [InlineData("UNKNOWN", "#F1F5F9", "#475569")]
    public void StatusBadgeConverters_Return_Expected_Colors(string status, string expectedBg, string expectedFg)
    {
        var bg = Assert.IsType<SolidColorBrush>(StatusBadgeBackgroundConverter.Instance.Convert(status, typeof(IBrush), null, CultureInfo.InvariantCulture));
        var fg = Assert.IsType<SolidColorBrush>(StatusBadgeForegroundConverter.Instance.Convert(status, typeof(IBrush), null, CultureInfo.InvariantCulture));
        Assert.Equal(Color.Parse(expectedBg), bg.Color);
        Assert.Equal(Color.Parse(expectedFg), fg.Color);
    }

    [Theory]
    [InlineData("IN_STOCK", "#0D2E25", "#6EE7B7")]
    [InlineData("PAID", "#0D2E25", "#6EE7B7")]
    [InlineData("LOW_STOCK", "#3B2B08", "#FCD34D")]
    [InlineData("SCHEDULED", "#3B2B08", "#FCD34D")]
    [InlineData("CRITICAL", "#3D1E0B", "#FDBA74")]
    [InlineData("UNPAID", "#3D1E0B", "#FDBA74")]
    [InlineData("OUT_OF_STOCK", "#3A181B", "#FCA5A5")]
    [InlineData("DEAD_LETTER", "#3A181B", "#FCA5A5")]
    [InlineData("CONFIRMED", "#0F2A38", "#7DD3FC")]
    [InlineData("MODERATE", "#2A1D42", "#C4B5FD")]
    [InlineData("UNKNOWN", "#1D2B2F", "#B4C6C8")]
    public void ThemeManager_Dark_StatusColors_Match_Spec(string status, string expectedBg, string expectedFg)
    {
        var (bg, fg) = ThemeManager.ResolveStatusColors(status, isDark: true);
        Assert.Equal(expectedBg, bg);
        Assert.Equal(expectedFg, fg);
    }

    [Fact]
    public void DisplayLabel_StockTier_And_YesNo_Converters_Work()
    {
        var ci = CultureInfo.InvariantCulture;

        Assert.Equal("Yes", YesNoConverter.Instance.Convert(true, typeof(string), null, ci));
        Assert.Equal("No", YesNoConverter.Instance.Convert(false, typeof(string), null, ci));

        Assert.Equal("In Stock", DisplayLabelConverter.Instance.Convert("IN_STOCK", typeof(string), null, ci));
        Assert.Equal("Low Stock", DisplayLabelConverter.Instance.Convert("LOW STOCK", typeof(string), null, ci));
        Assert.Equal("Out of Stock", DisplayLabelConverter.Instance.Convert("OUT_OF_STOCK", typeof(string), null, ci));
        Assert.Equal("Checked In", DisplayLabelConverter.Instance.Convert("CHECKED_IN", typeof(string), null, ci));
        Assert.Equal("Unpaid", DisplayLabelConverter.Instance.Convert("UNPAID", typeof(string), null, ci));

        Assert.Equal("Most Used", StockTierLabelConverter.Instance.Convert("MOST", typeof(string), null, ci));
        Assert.Equal("Occasional", StockTierLabelConverter.Instance.Convert("MODERATE", typeof(string), null, ci));
        Assert.Equal("Rare", StockTierLabelConverter.Instance.Convert("LEAST", typeof(string), null, ci));
        Assert.Equal("Not Used", StockTierLabelConverter.Instance.Convert("DORMANT", typeof(string), null, ci));
    }

    [Fact]
    public void SafeDecimal_SafeInt_And_EmptyFallback_Converters_Work()
    {
        var ci = CultureInfo.InvariantCulture;

        // SafeDecimalConverter
        Assert.Equal(12.5m, SafeDecimalConverter.Instance.Convert(12.5m, typeof(decimal?), null, ci));
        Assert.Equal(5m, SafeDecimalConverter.Instance.Convert(5, typeof(decimal?), null, ci));
        Assert.Equal(9.5m, SafeDecimalConverter.Instance.Convert(null, typeof(decimal?), "9.5", ci));
        Assert.Equal(3.25m, SafeDecimalConverter.Instance.Convert("3.25", typeof(decimal?), null, ci));
        Assert.Equal(0m, SafeDecimalConverter.Instance.Convert("bad", typeof(decimal?), null, ci));
        Assert.Equal(7m, SafeDecimalConverter.Instance.ConvertBack(7m, typeof(decimal), null, ci));
        Assert.Equal(4m, SafeDecimalConverter.Instance.ConvertBack(4, typeof(decimal), null, ci));
        Assert.Equal(2m, SafeDecimalConverter.Instance.ConvertBack(null, typeof(decimal), "2", ci));

        // SafeIntConverter
        Assert.Equal(3m, SafeIntConverter.Instance.Convert(3, typeof(decimal?), null, ci));
        Assert.Equal(4.5m, SafeIntConverter.Instance.Convert(4.5m, typeof(decimal?), null, ci));
        Assert.Equal(15m, SafeIntConverter.Instance.Convert(null, typeof(decimal?), "15", ci));
        Assert.Equal(4, SafeIntConverter.Instance.ConvertBack(3.6m, typeof(int), null, ci));
        Assert.Equal(8, SafeIntConverter.Instance.ConvertBack(8, typeof(int), null, ci));
        Assert.Equal(1, SafeIntConverter.Instance.ConvertBack(null, typeof(int), null, ci));

        // EmptyFallbackConverter
        Assert.Equal("None", EmptyFallbackConverter.Instance.Convert(null, typeof(string), null, ci));
        Assert.Equal("None", EmptyFallbackConverter.Instance.Convert("   ", typeof(string), null, ci));
        Assert.Equal("N/A", EmptyFallbackConverter.Instance.Convert("", typeof(string), "N/A", ci));
        Assert.Equal("Hello", EmptyFallbackConverter.Instance.Convert("Hello", typeof(string), "N/A", ci));
    }

    [Fact]
    public async Task ConfirmDialogViewModel_Confirm_Cancel_Choice_And_Supersede()
    {
        var vm = new ConfirmDialogViewModel();

        // Confirm
        var t1 = vm.ShowAsync(new ConfirmRequest("Delete?", "Are you sure?", "Yes", "No", IsDanger: true));
        Assert.True(vm.IsOpen);
        Assert.False(vm.IsInfo);
        vm.Confirm();
        Assert.True(await t1);
        Assert.False(vm.IsOpen);

        // Superseding cancels prior pending task with false
        var oldTask = vm.ShowAsync(new ConfirmRequest("Old", "Msg"));
        var newTask = vm.ShowChoiceAsync(new ConfirmRequest(
            "Pay", "Select mode", "Confirm", "Cancel", IsDanger: false,
            ChoiceLabel: "Mode", ChoiceOptions: ["CASH", "UPI", "CARD"], DefaultChoice: "UPI"));
        Assert.False(await oldTask);
        Assert.True(vm.HasChoice);
        Assert.True(vm.IsInfo);
        Assert.Equal("UPI", vm.SelectedChoice);
        vm.Confirm();
        Assert.Equal("UPI", await newTask);

        // Cancelling choice returns null
        var cancelled = vm.ShowChoiceAsync(new ConfirmRequest(
            "Pay", "Select mode", ChoiceOptions: ["CASH", "UPI"]));
        Assert.Equal("CASH", vm.SelectedChoice);
        vm.Cancel();
        Assert.Null(await cancelled);
    }

    [Fact]
    public async Task MedicineEntryDialogViewModel_Validates_And_Resets_External_Dispensed()
    {
        var vm = new MedicineEntryDialogViewModel();
        var draft = new PrescriptionLineVm
        {
            SuppressAutoQty = true,
            MedicineName = "Paracetamol",
            Unit = "TABLET",
            DispensingSource = "IN_CLINIC",
            QuantityPrescribed = 0m,
            QuantityDispensed = 0m
        };

        var task = vm.ShowAsync("Add Medicine", draft, isEditing: false);
        Assert.True(vm.IsOpen);
        Assert.True(vm.IsGivenNowEditable);

        // QuantityPrescribed <= 0 blocked
        vm.Save();
        Assert.True(vm.IsOpen);
        Assert.NotNull(vm.InlineError);

        // Negative dispensed blocked
        draft.QuantityPrescribed = 5m;
        draft.QuantityDispensed = -1m;
        vm.Save();
        Assert.NotNull(vm.InlineError);

        // Dispensed > prescribed blocked
        draft.QuantityDispensed = 6m;
        vm.Save();
        Assert.NotNull(vm.InlineError);

        // Switching to external resets QuantityDispensed to 0 and saves
        draft.DispensingSource = "EXTERNAL_PHARMACY";
        Assert.False(vm.IsGivenNowEditable);
        vm.Save();
        var saved = await task;
        Assert.NotNull(saved);
        Assert.Equal(0m, saved!.QuantityDispensed);
        Assert.False(vm.IsOpen);

        // Cancel returns null
        var cancelTask = vm.ShowAsync("Edit", new PrescriptionLineVm { MedicineName = "X", QuantityPrescribed = 2m }, isEditing: true);
        Assert.Equal("Save Changes", vm.SaveButtonLabel);
        vm.Cancel();
        Assert.Null(await cancelTask);
    }

    [Fact]
    public async Task MedicineEntryDialogViewModel_Selecting_Bottle_Resets_Leftover_Tablet_Qty_To_One()
    {
        var vm = new MedicineEntryDialogViewModel();
        var draft = new PrescriptionLineVm
        {
            MedicineName = "",
            Unit = "TABLET",
            DispensingSource = "IN_CLINIC",
            Frequency = "Morning & Night (1-0-1)",
            Duration = "5 days",
            QuantityPrescribed = 1m,
            QuantityDispensed = 1m
        };
        draft.RecalculateEstimatedQuantity();
        Assert.Equal(10m, draft.QuantityPrescribed);

        var bottle = new MedicinePickerOption(Guid.NewGuid(), "Honicof [IN STOCK: 19 btls]", "Honicof", "BOTTLE", 85m, "IN_STOCK");
        var tablet = new MedicinePickerOption(Guid.NewGuid(), "Crocin [IN STOCK: 50 tabs]", "Crocin", "TABLET", 5m, "IN_STOCK");
        var task = vm.ShowAsync("Add Medicine", draft, isEditing: false, catalog: [bottle, tablet]);

        vm.SelectedMedicineChoice = vm.AllMedicineChoices.Single(x => x.Name == "Honicof");
        Assert.Equal("BOTTLE", draft.Unit);
        Assert.Equal(1m, draft.QuantityPrescribed);
        Assert.Equal(1m, draft.QuantityDispensed);

        vm.SelectedMedicineChoice = vm.AllMedicineChoices.Single(x => x.Name == "Crocin");
        Assert.Equal("TABLET", draft.Unit);
        Assert.Equal(10m, draft.QuantityPrescribed);
        Assert.Equal(10m, draft.QuantityDispensed);

        // Switching back from TABLET (10) to BOTTLE resets to 1
        vm.SelectedMedicineChoice = vm.AllMedicineChoices.Single(x => x.Name == "Honicof");
        Assert.Equal(1m, draft.QuantityPrescribed);
        Assert.Equal(1m, draft.QuantityDispensed);

        vm.Save();
        var saved = await task;
        Assert.NotNull(saved);
        Assert.Equal(1m, saved!.QuantityPrescribed);
        Assert.Equal(1m, saved.QuantityDispensed);
    }

    [Fact]
    public async Task TreatmentsViewModel_Crud_Filter_And_ConfirmDelete()
    {
        using var fx = new TestFixture();
        var vm = new TreatmentsViewModel(fx.Treatments, fx.Settings, new NoOpFileDialogService());
        string? lastError = null;
        vm.NotificationRaised += (msg, isErr) => { if (isErr) lastError = msg; };

        await vm.LoadAsync();
        Assert.Equal("0 treatments", vm.CountSummary);
        Assert.False(vm.HasItems);

        vm.NewTreatmentName = "ECG";
        vm.NewTreatmentFee = 300m;
        await vm.AddTreatmentAsync();
        Assert.Equal("1 treatment", vm.CountSummary);
        Assert.True(vm.HasItems);

        // Duplicate rejected with error
        vm.NewTreatmentName = "ecg";
        vm.NewTreatmentFee = 100m;
        await vm.AddTreatmentAsync();
        Assert.NotNull(lastError);

        vm.NewTreatmentName = "Dressing";
        vm.NewTreatmentFee = 150m;
        await vm.AddTreatmentAsync();
        Assert.Equal("2 treatments", vm.CountSummary);

        // Search filters list
        vm.SearchQuery = "dress";
        Assert.Single(vm.FilteredTreatments);
        vm.SearchQuery = "";
        Assert.Equal(2, vm.FilteredTreatments.Count);

        // Edit flow
        vm.StartEdit(vm.FilteredTreatments[0]);
        Assert.True(vm.IsEditing);
        vm.EditFee = 200m;
        await vm.SaveEditAsync();
        Assert.False(vm.IsEditing);
        Assert.Contains(vm.FilteredTreatments, t => t.Fee == 200m);

        // Delete cancelled keeps row; delete confirmed removes it
        vm.ConfirmationHandler = _ => Task.FromResult(false);
        await vm.RemoveTreatmentAsync(vm.FilteredTreatments[0]);
        Assert.Equal(2, vm.FilteredTreatments.Count);

        vm.ConfirmationHandler = _ => Task.FromResult(true);
        await vm.RemoveTreatmentAsync(vm.FilteredTreatments[0]);
        Assert.Single(vm.FilteredTreatments);
    }

    [Fact]
    public async Task WalkInDialogViewModel_Validates_And_Creates_CheckedIn_WalkIn()
    {
        using var fx = new TestFixture();
        var vm = new WalkInDialogViewModel(fx.Patients, fx.Appointments, fx.Settings);
        Guid? openedApptId = null;
        vm.OpenConsultationRequested += id => { openedApptId = id; return Task.CompletedTask; };

        await vm.OpenAsync(startWithNewPatient: true);
        Assert.True(vm.IsOpen);
        Assert.Equal(0, vm.SelectedTabIndex);

        // Validation checks
        await vm.StartWalkInAsync();
        Assert.Contains("name", vm.InlineError, StringComparison.OrdinalIgnoreCase);

        vm.FullName = "Walkin User";
        await vm.StartWalkInAsync();
        Assert.Contains("phone", vm.InlineError, StringComparison.OrdinalIgnoreCase);

        vm.PhoneE164 = "+919876500001";
        vm.DobOrAgeInput = "invalid-dob";
        await vm.StartWalkInAsync();
        Assert.Contains("DOB", vm.InlineError, StringComparison.OrdinalIgnoreCase);

        vm.DobOrAgeInput = "11/9/05";
        vm.NormalizeDobInput();
        Assert.Equal("11-09-2005", vm.DobOrAgeInput);

        vm.ChiefComplaint = "Fever";
        await vm.StartWalkInAsync();
        Assert.False(vm.IsOpen);
        Assert.NotNull(openedApptId);

        // Existing patient match via unique search text
        openedApptId = null;
        await vm.OpenAsync(startWithNewPatient: false);
        Assert.Equal(1, vm.SelectedTabIndex);
        vm.PatientSearchText = "Walkin User";
        await vm.StartWalkInAsync();
        Assert.False(vm.IsOpen);
        Assert.NotNull(openedApptId);
    }

    [Fact]
    public async Task BookAppointmentDialogViewModel_Books_And_Reschedules()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Booker One", null, false, "MALE", null, "+919800050005",
            null, null, null, null, null, null, null, null, "NONE", false))).Value!.Patient;
        var vm = new BookAppointmentDialogViewModel(fx.Appointments, fx.Patients, fx.Settings);
        var savedCount = 0;
        vm.Saved += _ => { savedCount++; return Task.CompletedTask; };

        await vm.OpenForNewAsync(DateTime.Today);
        vm.BookingDate = null;
        await vm.SaveAsync();
        Assert.Contains("date", vm.InlineError, StringComparison.OrdinalIgnoreCase);

        vm.BookingDate = DateTime.Today;
        vm.StartTime = null;
        await vm.SaveAsync();
        Assert.Contains("time", vm.InlineError, StringComparison.OrdinalIgnoreCase);

        await vm.OpenForPatientAsync(p.Id, DateTime.Today);
        vm.StartTime = new TimeSpan(10, 0, 0);
        vm.DurationMinutes = 20;
        vm.ChiefComplaint = "Checkup";
        await vm.SaveAsync();
        Assert.False(vm.IsOpen);
        Assert.Equal(1, savedCount);

        var booked = (await fx.Appointments.GetByPatientAsync(p.Id)).Single();
        var row = new AppointmentRow(booked.Id, p.Id, "10:00–10:20", p.FullName, "SCHEDULED", "Checkup", false);
        await vm.OpenForRescheduleAsync(row, DateTime.Today);
        Assert.True(vm.IsRescheduling);
        Assert.Equal(20, vm.DurationMinutes);
        vm.StartTime = new TimeSpan(11, 30, 0);
        await vm.SaveAsync();
        Assert.False(vm.IsOpen);
        Assert.Equal(2, savedCount);
    }

    [Fact]
    public async Task DashboardViewModel_Loads_Counts_And_Handles_Queue_Actions()
    {
        using var fx = new TestFixture();
        var p = (await fx.Patients.CreateAsync(new PatientUpsertCommand(
            "Dash Patient", null, false, "FEMALE", null, "+919800060006",
            null, null, null, null, null, null, null, null, "WHATSAPP", false))).Value!.Patient;

        // Stock in each attention bucket
        var mLow = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand("D-LOW", "LowMed", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        var mCrit = (await fx.Inventory.CreateAsync(new MedicineUpsertCommand("D-CRIT", "CritMed", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m))).Value!;
        await fx.Inventory.CreateAsync(new MedicineUpsertCommand("D-OUT", "OutMed", null, null, null, null, 1m, 2m, "TABLET", null, null, 10m, 2m));
        await fx.Inventory.RestockAsync(mLow.Id, new RestockCommand(5m, "TABLET", "B1", null, null));
        await fx.Inventory.RestockAsync(mCrit.Id, new RestockCommand(2m, "TABLET", "B1", null, null));

        var localDay = DateOnly.FromDateTime(DateTime.Now);
        var slot1 = new DateTimeOffset(localDay.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Local)).ToUniversalTime();
        var slot2 = slot1.AddMinutes(30);
        var a1 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, slot1, 15, "Headache", null, true, false))).Value!;
        var a2 = (await fx.Appointments.BookAsync(new BookAppointmentCommand(p.Id, slot2, 15, "Fever", null, false, false))).Value!;

        var vm = new DashboardViewModel(fx.Appointments, fx.Inventory, fx.Patients);
        Guid? openedId = null;
        vm.OpenConsultationRequested += id => { openedId = id; return Task.CompletedTask; };
        var walkInTriggered = false;
        vm.WalkInRequested += () => { walkInTriggered = true; return Task.CompletedTask; };

        await vm.LoadAsync();
        Assert.Equal(2, vm.TodaysApptCount);
        Assert.Equal(0, vm.CheckedInCount);
        Assert.Equal(2, vm.PendingRemindersCount);
        Assert.Equal(1, vm.LowStockCount);
        Assert.Equal(1, vm.CriticalCount);
        Assert.Equal(1, vm.OutOfStockCount);
        Assert.Equal(3, vm.StockAttention.Count);
        Assert.Equal(2, vm.Queue.Count);

        await vm.CheckInAsync(vm.Queue.Single(q => q.AppointmentId == a1.Id));
        Assert.Equal(1, vm.CheckedInCount);

        await vm.MarkNoShowAsync(vm.Queue.Single(q => q.AppointmentId == a2.Id));
        Assert.Single(vm.Queue);

        await vm.OpenConsultationAsync(vm.Queue[0]);
        Assert.Equal(a1.Id, openedId);

        await vm.StartWalkInAsync();
        Assert.True(walkInTriggered);
    }

    [Fact]
    public void FriendlyErrors_Translates_Common_Exceptions_To_Plain_English()
    {
        var locked = new Microsoft.Data.Sqlite.SqliteException("SQLite Error 5: 'database is locked'.", 5);
        Assert.Contains("other open copy", FriendlyErrors.Describe(locked, "saving"), StringComparison.OrdinalIgnoreCase);

        var disk = new IOException("There is not enough space on the disk.");
        Assert.Contains("storage space", FriendlyErrors.Describe(disk, "saving"), StringComparison.OrdinalIgnoreCase);

        var net = new HttpRequestException("Connection refused");
        Assert.Contains("internet", FriendlyErrors.Describe(net, "checking for updates"), StringComparison.OrdinalIgnoreCase);

        var fmt = new FormatException("String '2026-12-28T12.04.16Z' was not recognized as a valid DateTime.");
        Assert.Contains("date or number", FriendlyErrors.Describe(fmt, "loading analytics"), StringComparison.OrdinalIgnoreCase);

        var smtp = new InvalidOperationException("SMTP authentication failed");
        Assert.Contains("mail server", FriendlyErrors.Describe(smtp, "sending email"), StringComparison.OrdinalIgnoreCase);

        var unknown = new InvalidOperationException("boom");
        Assert.Contains("Support Bundle", FriendlyErrors.Describe(unknown, "loading patients"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SupportBundle_Exports_Summary_And_Logs_Without_Database()
    {
        using var fx = new TestFixture();
        File.WriteAllText(Path.Combine(fx.Paths.LogsDirectory, "app-test.log"), "sample log line");
        var zipPath = Path.Combine(fx.Paths.RootDirectory, "support.zip");

        await SupportBundle.ExportBundleAsync(fx.Paths, zipPath);

        Assert.True(File.Exists(zipPath));
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("support-info.txt", entries);
        Assert.Contains("logs/app-test.log", entries);
        Assert.DoesNotContain(entries, e => e.EndsWith(".db", StringComparison.OrdinalIgnoreCase));

        using var reader = new StreamReader(zip.GetEntry("support-info.txt")!.Open());
        var summary = await reader.ReadToEndAsync();
        Assert.Contains("DB Check:", summary);
        Assert.Contains("ok", summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToastItem_CopyCommand_Invokes_Handler_And_Updates_Label()
    {
        string? copied = null;
        var item = new ToastItem("Something went wrong", isError: true, _ => { }, text => copied = text);

        item.CopyCommand.Execute(null);

        Assert.Equal("Something went wrong", copied);
        Assert.Equal("Copied", item.CopyLabel);
    }

    [Fact]
    public async Task MedicineEntryDialogViewModel_UnifiedPicker_AutoSetsSource_AddsCustom_And_RemovesExternal()
    {
        var vm = new MedicineEntryDialogViewModel();
        string? added = null;
        string? removed = null;
        vm.ExternalMedicineAdded = n => added = n;
        vm.ExternalMedicineRemoved = n => removed = n;

        var inStock = new MedicinePickerOption(Guid.NewGuid(), "Crocine [IN STOCK: 20 tabs]", "Crocine", "TABLET", 5m, "IN_STOCK");
        var outStock = new MedicinePickerOption(Guid.NewGuid(), "SyrupX [OUT OF STOCK: 0 ml]", "SyrupX", "ML", 40m, "OUT_OF_STOCK");

        var task = vm.ShowAsync("Add Medicine", new PrescriptionLineVm { QuantityPrescribed = 1 }, false, [inStock, outStock], ["OldExt", "crocine"]);
        Assert.Equal(3, vm.AllMedicineChoices.Count);
        Assert.DoesNotContain(vm.AllMedicineChoices, x => !x.IsCatalog && string.Equals(x.Name, "Crocine", StringComparison.OrdinalIgnoreCase));
        Assert.False(vm.AllMedicineChoices[0].CanRemove);
        Assert.True(vm.AllMedicineChoices[2].CanRemove);

        // Picking in-stock clinic med auto-sets IN_CLINIC and allows changing source
        vm.SelectedMedicineChoice = vm.AllMedicineChoices[0];
        Assert.True(vm.Draft!.IsInClinic);
        Assert.True(vm.CanChangeSource);

        // Picking out-of-stock clinic med auto-sets EXTERNAL_PHARMACY
        vm.SelectedMedicineChoice = vm.AllMedicineChoices[1];
        Assert.False(vm.Draft!.IsInClinic);
        Assert.False(vm.CanChangeSource);

        // Adding a new medicine adds it to the list, selects it, and sets EXTERNAL_PHARMACY
        vm.AddOrSelectCustomMedicine("NewOutsideMed");
        Assert.Equal("NewOutsideMed", added);
        Assert.Equal(4, vm.AllMedicineChoices.Count);
        Assert.False(vm.Draft!.IsInClinic);
        Assert.False(vm.CanChangeSource);

        // Removing a remembered outside med removes it and invokes callback
        vm.AllMedicineChoices.Single(x => x.Name == "OldExt").RemoveCommand.Execute(null);
        Assert.Equal("OldExt", removed);
        Assert.DoesNotContain(vm.AllMedicineChoices, x => x.Name == "OldExt");

        vm.Save();
        var saved = await task;
        Assert.NotNull(saved);
        Assert.Equal("NewOutsideMed", saved!.MedicineName);
        Assert.Equal("EXTERNAL_PHARMACY", saved.DispensingSource);
        Assert.Equal(0m, saved.QuantityDispensed);

        // Regression: CopyFrom must copy MedicineId, MedicineName, Unit, and StockBadge when editing an external item into an in-stock item.
        var original = new PrescriptionLineVm
        {
            MedicineId = null,
            MedicineName = "Sumo",
            Unit = "TABLET",
            DispensingSource = "EXTERNAL_PHARMACY",
            StockBadge = "Pharmacy"
        };
        var medId = Guid.NewGuid();
        var edited = original.Clone();
        edited.MedicineId = medId;
        edited.MedicineName = "Sumo";
        edited.Unit = "CAPSULE";
        edited.DispensingSource = "IN_CLINIC";
        edited.StockBadge = "IN STOCK • CAPSULE";
        edited.UnitPrice = 65m;
        edited.QuantityDispensed = 7m;

        original.CopyFrom(edited);
        Assert.Equal(medId, original.MedicineId);
        Assert.Equal("CAPSULE", original.Unit);
        Assert.Equal("IN STOCK • CAPSULE", original.StockBadge);
        Assert.Equal("IN_CLINIC", original.DispensingSource);
        Assert.Equal(65m, original.UnitPrice);
    }

    [Fact]
    public async Task SettingsViewModel_AutoSaves_And_Flushes_Header_Changes()
    {
        using var fx = new TestFixture();
        var updates = new AppUpdateService(fx.Settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppUpdateService>.Instance);
        var vm = new SettingsViewModel(fx.Settings, fx.Outbox, fx.Backup, fx.Paths, new NoOpFileDialogService(), updates)
        {
            AutoSaveDebounce = TimeSpan.FromMilliseconds(40)
        };
        var headerRefreshes = 0;
        vm.SettingsChanged += () => { headerRefreshes++; return Task.CompletedTask; };

        await vm.LoadAsync();
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Auto-save on", vm.AutoSaveStatus);

        // Non-header edit auto-saves after debounce without triggering header refresh
        vm.DoctorPhone = "+919876500000";
        Assert.True(vm.HasUnsavedChanges);
        await Task.Delay(250);
        Assert.False(vm.HasUnsavedChanges);
        Assert.StartsWith("Saved ", vm.AutoSaveStatus);
        Assert.Equal(0, headerRefreshes);
        Assert.Equal("+919876500000", await fx.Settings.GetAsync(MedLedger.SharedKernel.SettingsKeys.DoctorPhone));

        // Header edit flushed immediately persists and notifies header refresh
        vm.AutoSaveDebounce = TimeSpan.FromSeconds(30);
        vm.ClinicName = "Auto Saved Clinic";
        Assert.True(vm.HasUnsavedChanges);
        await vm.FlushPendingSaveAsync();
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal(1, headerRefreshes);
        Assert.Equal("Auto Saved Clinic", await fx.Settings.GetAsync(MedLedger.SharedKernel.SettingsKeys.ClinicName));
    }
}
