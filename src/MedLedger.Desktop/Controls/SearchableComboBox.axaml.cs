using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.Controls;

public partial class SearchableComboBox : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SearchableComboBox, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<object?> SelectedItemProperty =
        AvaloniaProperty.Register<SearchableComboBox, object?>(nameof(SelectedItem), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<SearchableComboBox, string?>(nameof(Text), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<bool> AllowCustomTextProperty =
        AvaloniaProperty.Register<SearchableComboBox, bool>(nameof(AllowCustomText));

    public static readonly StyledProperty<string> WatermarkProperty =
        AvaloniaProperty.Register<SearchableComboBox, string>(nameof(Watermark), "Select...");

    public static readonly StyledProperty<string> SearchWatermarkProperty =
        AvaloniaProperty.Register<SearchableComboBox, string>(nameof(SearchWatermark), "Search...");

    public static readonly StyledProperty<double> MaxDropDownHeightProperty =
        AvaloniaProperty.Register<SearchableComboBox, double>(nameof(MaxDropDownHeight), 220);

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<SearchableComboBox, IDataTemplate?>(nameof(ItemTemplate));

    public event Action<string>? CustomTextCommitted;
    public event Action<object>? ItemCommittedViaEnter;

    private INotifyCollectionChanged? _subscribedCollection;
    private bool _suppressSelectionCommit;

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool AllowCustomText
    {
        get => GetValue(AllowCustomTextProperty);
        set => SetValue(AllowCustomTextProperty, value);
    }

    public string Watermark
    {
        get => GetValue(WatermarkProperty);
        set => SetValue(WatermarkProperty, value);
    }

    public string SearchWatermark
    {
        get => GetValue(SearchWatermarkProperty);
        set => SetValue(SearchWatermarkProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public SearchableComboBox()
    {
        InitializeComponent();
        UpdateDisplay();
        SearchTextBox.Watermark = SearchWatermark;
        OptionsScrollViewer.MaxHeight = MaxDropDownHeight;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeManager.ThemeChanged += OnThemeChanged;
        UpdateDisplay();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => UpdateDisplay();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemsSourceProperty)
        {
            if (_subscribedCollection != null)
                _subscribedCollection.CollectionChanged -= OnItemsCollectionChanged;
            _subscribedCollection = change.NewValue as INotifyCollectionChanged;
            if (_subscribedCollection != null)
                _subscribedCollection.CollectionChanged += OnItemsCollectionChanged;

            if (DropDownPopup.IsOpen)
                RefreshOptions(SearchTextBox.Text ?? "");
            UpdateDisplay();
        }
        else if (change.Property == SelectedItemProperty || change.Property == TextProperty || change.Property == WatermarkProperty)
        {
            UpdateDisplay();
        }
        else if (change.Property == SearchWatermarkProperty)
        {
            SearchTextBox.Watermark = SearchWatermark;
        }
        else if (change.Property == MaxDropDownHeightProperty)
        {
            OptionsScrollViewer.MaxHeight = MaxDropDownHeight;
        }
        else if (change.Property == ItemTemplateProperty)
        {
            OptionsList.ItemTemplate = ItemTemplate;
        }
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (DropDownPopup.IsOpen)
            RefreshOptions(SearchTextBox.Text ?? "");
    }

    private void UpdateDisplay()
    {
        string? display = null;
        if (AllowCustomText)
        {
            display = !string.IsNullOrWhiteSpace(Text)
                ? Text
                : SelectedItem?.ToString();
        }
        else
        {
            display = SelectedItem?.ToString();
        }

        if (string.IsNullOrWhiteSpace(display))
        {
            DisplayTextBlock.Text = Watermark;
            DisplayTextBlock.Foreground = ThemeManager.ResolveBrush(DisplayTextBlock, "MlPlaceholder", "#94A3B8");
        }
        else
        {
            DisplayTextBlock.Text = display;
            DisplayTextBlock.Foreground = ThemeManager.ResolveBrush(DisplayTextBlock, "MlForeground", "#0F172A");
        }
    }

    private void OnTriggerClick(object? sender, RoutedEventArgs e)
    {
        if (!IsEffectivelyEnabled)
            return;

        if (DropDownPopup.IsOpen)
        {
            DropDownPopup.IsOpen = false;
            return;
        }

        PopupBorder.Width = Math.Max(200, TriggerButton.Bounds.Width);
        SearchTextBox.Text = "";
        ClearSearchButton.IsVisible = false;
        RefreshOptions("");
        DropDownPopup.IsOpen = true;
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        TriggerButton.Classes.Add("open");
        Dispatcher.UIThread.Post(() =>
        {
            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
        });
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        TriggerButton.Classes.Remove("open");
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = SearchTextBox.Text ?? "";
        ClearSearchButton.IsVisible = !string.IsNullOrEmpty(query);
        RefreshOptions(query);
    }

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        SearchTextBox.Text = "";
        SearchTextBox.Focus();
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DropDownPopup.IsOpen = false;
            TriggerButton.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (OptionsList.ItemCount > 0)
            {
                OptionsList.Focus();
                if (OptionsList.SelectedIndex < 0)
                    OptionsList.SelectedIndex = 0;
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (OptionsList.SelectedItem is not null && !string.IsNullOrWhiteSpace(SearchTextBox.Text))
            {
                CommitItem(OptionsList.SelectedItem, viaEnter: true);
            }
            else if (OptionsList.ItemCount > 0 && !string.IsNullOrWhiteSpace(SearchTextBox.Text))
            {
                var first = OptionsList.Items[0];
                if (first is not null) CommitItem(first, viaEnter: true);
            }
            else if (AllowCustomText && !string.IsNullOrWhiteSpace(SearchTextBox.Text))
            {
                CommitCustomText(SearchTextBox.Text.Trim());
            }
            else if (OptionsList.SelectedItem is not null)
            {
                CommitItem(OptionsList.SelectedItem, viaEnter: true);
            }
            e.Handled = true;
        }
    }

    private void OnOptionsListTapped(object? sender, TappedEventArgs e)
    {
        for (var cur = e.Source as Visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (cur is Button)
                return;
            if (cur is ListBoxItem { DataContext: { } item })
            {
                CommitItem(item);
                e.Handled = true;
                return;
            }
        }
    }

    private void OnUseCustomClick(object? sender, RoutedEventArgs e)
    {
        var query = (SearchTextBox.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(query))
            CommitCustomText(query);
    }

    private void CommitItem(object item, bool viaEnter = false)
    {
        _suppressSelectionCommit = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, item);
            SetCurrentValue(TextProperty, item.ToString() ?? "");
        }
        finally
        {
            _suppressSelectionCommit = false;
        }

        UpdateDisplay();
        DropDownPopup.IsOpen = false;
        TriggerButton.Focus();
        if (viaEnter)
            ItemCommittedViaEnter?.Invoke(item);
    }

    private void CommitCustomText(string value)
    {
        _suppressSelectionCommit = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, null);
            SetCurrentValue(TextProperty, value);
        }
        finally
        {
            _suppressSelectionCommit = false;
        }

        UpdateDisplay();
        DropDownPopup.IsOpen = false;
        TriggerButton.Focus();
        CustomTextCommitted?.Invoke(value);
    }

    private void RefreshOptions(string query)
    {
        if (_suppressSelectionCommit) return;

        var trimmed = query.Trim();
        var filtered = new List<object>();
        var exactMatch = false;

        if (ItemsSource != null)
        {
            foreach (var item in ItemsSource)
            {
                if (item is null) continue;
                var text = item.ToString() ?? "";
                if (trimmed.Length == 0 || text.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    filtered.Add(item);
                    if (string.Equals(text, trimmed, StringComparison.OrdinalIgnoreCase))
                        exactMatch = true;
                }
            }
        }

        OptionsList.ItemsSource = filtered;

        // Highlight the currently selected item if it's in the visible list
        object? activeMatch = null;
        if (SelectedItem != null)
            activeMatch = filtered.FirstOrDefault(x => Equals(x, SelectedItem));
        else if (AllowCustomText && !string.IsNullOrWhiteSpace(Text))
            activeMatch = filtered.FirstOrDefault(x => string.Equals(x.ToString(), Text, StringComparison.OrdinalIgnoreCase));

        OptionsList.SelectedItem = activeMatch;

        var showCustom = AllowCustomText && trimmed.Length > 0 && !exactMatch;
        UseCustomButton.IsVisible = showCustom;
        if (showCustom)
            UseCustomButton.Content = $"Use \"{trimmed}\"";

        EmptyTextBlock.IsVisible = filtered.Count == 0 && !showCustom;
        OptionsScrollViewer.IsVisible = filtered.Count > 0;
    }
}
