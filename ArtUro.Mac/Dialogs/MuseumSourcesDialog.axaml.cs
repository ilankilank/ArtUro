using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AtelierIndexDesktop.Dialogs;

public partial class MuseumSourcesDialog : Window
{
    private sealed record SourceControls(Border Row, CheckBox Check, TextBlock Name, TextBlock State, Button Configure);
    private readonly IReadOnlyList<MuseumSourceInfo> _sources;
    private readonly IReadOnlyList<MuseumSourceCategory> _categories;
    private readonly Dictionary<MuseumSources, SourceControls> _rows = [];
    private readonly Dictionary<MuseumSourceGroup, Button> _categoryButtons = [];
    private readonly MuseumSources _initialSources;
    private MuseumSources _draftSources;
    private MuseumSourceGroup _category = MuseumSourceGroup.Museums;
    private List<MuseumSourceInfo> _visibleSources = [];
    private bool _syncingChecks;
    private bool _syncingNavigation;
    private bool _openingSettings;
    private bool? _compact;
    private string? _feedback;

    internal MuseumSources SelectedSources { get; private set; }
    internal bool SelectionConfirmed { get; private set; }

    public MuseumSourcesDialog() : this(MuseumSourceCatalog.Default) { }

    internal MuseumSourcesDialog(MuseumSources initialSources)
    {
        InitializeComponent();
        MuseumClient.Configure(SettingsStore.Load());
        SelectedSources = _initialSources = _draftSources = MuseumClient.WithoutSuspendedSources(initialSources);
        _sources = MuseumSourceInfo.FromCatalog();
        _categories = new (MuseumSourceGroup Group, string Name)[]
        {
            (MuseumSourceGroup.All, "Tutte le fonti"), (MuseumSourceGroup.Museums, "Musei"),
            (MuseumSourceGroup.Archives, "Archivi e immagini"), (MuseumSourceGroup.Catalogs, "Cataloghi"),
            (MuseumSourceGroup.Keys, "Con chiave"), (MuseumSourceGroup.Inactive, "Non attive")
        }.Select(category => new MuseumSourceCategory(category.Group, category.Name,
            _sources.Count(source => category.Group == MuseumSourceGroup.All || source.Group == category.Group))).ToList();

        BuildCategories();
        foreach (var source in _sources) BuildSourceRow(source);
        SourcesSearchBox.Resources["TextControlBorderBrushFocused"] = AvaloniaThemeManager.Brush("VermilionBrush");
        SourcesSearchBox.TextChanged += (_, _) => { if (!_syncingNavigation) { _feedback = null; RefreshViews(resetScroll: true); } };
        SourceCategoryComboBox.ItemsSource = _categories;
        SourceCategoryComboBox.SelectionChanged += (_, _) =>
        {
            if (!_syncingNavigation && SourceCategoryComboBox.SelectedItem is MuseumSourceCategory category) SelectCategory(category.Group);
        };
        SelectAllButton.Click += (_, _) => SetVisible(true);
        DeselectAllButton.Click += (_, _) => SetVisible(false);
        CancelButton.Click += (_, _) => Close();
        ApplyButton.Click += (_, _) => Apply();
        SizeChanged += (_, _) => ArrangeLayout();
        RefreshViews();
        ArrangeLayout();
    }

    private void BuildCategories()
    {
        foreach (var category in _categories)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            grid.Children.Add(new TextBlock { Text = category.Name, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var count = new TextBlock { Text = category.Count.ToString(CultureInfo.InvariantCulture), FontSize = 11, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 1); grid.Children.Add(count);
            var button = new Button { Content = grid, Tag = category.Group, Classes = { "museum-category" } };
            AutomationProperties.SetName(button, category.ToString());
            button.Click += (_, _) => SelectCategory(category.Group);
            _categoryButtons[category.Group] = button;
            SourceCategoriesPanel.Children.Add(button);
        }
    }

    private void BuildSourceRow(MuseumSourceInfo source)
    {
        var name = new TextBlock { Text = source.Name, FontFamily = new FontFamily("Georgia"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("InkBrush") };
        var description = new TextBlock { Text = source.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") };
        var stateText = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        var stateGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("12,*"), Margin = new Thickness(0, 1, 0, 0) };
        var iconName = !source.CatalogAvailable ? "MuseumInactiveIcon" : source.NeedsKey ? "MuseumKeyIcon" : source.Group == MuseumSourceGroup.Catalogs || source.Source == MuseumSources.NgaWashington ? "MuseumBookIcon" : "MuseumImageIcon";
        stateGrid.Children.Add(new Path { Data = (Geometry)Resources[iconName]!, Width = 12, Height = 12, Classes = { "editorial-glyph" } });
        Grid.SetColumn(stateText, 1); stateText.Margin = new Thickness(5, 0, 0, 0); stateGrid.Children.Add(stateText);
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(name); content.Children.Add(description); content.Children.Add(stateGrid);
        var check = new CheckBox { Content = content, Tag = source.Source, Classes = { "museum-source" } };
        AutomationProperties.SetName(check, source.Name);
        ToolTip.SetTip(check, source.Description);
        check.IsCheckedChanged += (_, _) => OnSourceChecked(source, check);
        var configure = new Button { Content = "Configura", Classes = { "editorial-link" }, FontSize = 11, Margin = new Thickness(8, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, Tag = source.Source };
        AutomationProperties.SetName(configure, $"Configura chiave di {source.Name}");
        configure.Click += async (_, _) => await ConfigureSourceAsync(source.Source);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(check); Grid.SetColumn(configure, 1); grid.Children.Add(configure);
        var row = new Border { Child = grid, Tag = source.Source, BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"), BorderThickness = new Thickness(0, 0, 0, 1) };
        _rows[source.Source] = new SourceControls(row, check, name, stateText, configure);
        SourcesStackPanel.Children.Add(row);
    }

    private void OnSourceChecked(MuseumSourceInfo source, CheckBox check)
    {
        if (_syncingChecks) return;
        if (check.IsChecked == true && !source.IsSelectable)
        {
            // A saved unavailable selection may be removed, but cannot be newly enabled.
            _syncingChecks = true;
            try { check.IsChecked = _draftSources.HasFlag(source.Source); }
            finally { _syncingChecks = false; }
            return;
        }
        _draftSources = check.IsChecked == true ? _draftSources | source.Source : _draftSources & ~source.Source;
        _feedback = null;
        RefreshViews();
    }

    private void SelectCategory(MuseumSourceGroup category)
    {
        _category = category;
        _syncingNavigation = true;
        try { SourcesSearchBox.Text = string.Empty; }
        finally { _syncingNavigation = false; }
        _feedback = null;
        RefreshViews(resetScroll: true);
    }

    private static string NormalizeSearch(string value) => new(value.Normalize(NormalizationForm.FormD)
        .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark).Select(char.ToUpperInvariant).ToArray());

    private void RefreshViews(bool resetScroll = false)
    {
        var query = SourcesSearchBox.Text?.Trim() ?? string.Empty;
        var terms = NormalizeSearch(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _visibleSources = _sources.Where(source => terms.Length > 0
            ? terms.All(term => NormalizeSearch(source.Name + " " + source.Description + " " + source.State).Contains(term, StringComparison.Ordinal))
            : _category == MuseumSourceGroup.All || source.Group == _category).ToList();
        var visible = _visibleSources.Select(source => source.Source).ToHashSet();
        _syncingChecks = true;
        try
        {
            foreach (var source in _sources)
            {
                var controls = _rows[source.Source];
                var selected = _draftSources.HasFlag(source.Source);
                controls.Row.IsVisible = visible.Contains(source.Source);
                controls.Check.IsChecked = selected;
                controls.Check.IsEnabled = source.IsSelectable || selected;
                controls.Name.Foreground = AvaloniaThemeManager.Brush(source.IsSelectable ? "InkBrush" : "TextMutedBrush");
                controls.State.Text = source.State;
                controls.Configure.IsVisible = source.NeedsKey && !source.IsSelectable;
            }
        }
        finally { _syncingChecks = false; }

        var activeCategory = terms.Length > 0 ? MuseumSourceGroup.All : _category;
        foreach (var (group, button) in _categoryButtons) button.Classes.Set("selected", group == activeCategory);
        _syncingNavigation = true;
        try { SourceCategoryComboBox.SelectedItem = _categories.Single(category => category.Group == activeCategory); }
        finally { _syncingNavigation = false; }
        SourcesResultLabel.Text = $"{(terms.Length > 0 ? "Risultati" : _categories.Single(category => category.Group == _category).Name)} · {_visibleSources.Count}";
        NoSourcesFoundText.IsVisible = _visibleSources.Count == 0;
        SelectAllButton.IsEnabled = _visibleSources.Any(source => source.IsSelectable && !_draftSources.HasFlag(source.Source));
        DeselectAllButton.IsEnabled = _visibleSources.Any(source => _draftSources.HasFlag(source.Source));

        var missingKeys = _sources.Count(source => source.NeedsKey && !source.IsSelectable);
        var inactive = _sources.Count(source => !source.CatalogAvailable);
        SourcesOverviewText.Text = $"{_sources.Count} fonti · {(missingKeys > 0 ? $"{missingKeys} chiavi da impostare" : "chiavi opzionali impostate")} · {inactive} non attiva";
        var selectedCount = _sources.Count(source => _draftSources.HasFlag(source.Source));
        var usableCount = _sources.Count(source => source.IsSelectable && _draftSources.HasFlag(source.Source));
        SelectedSourcesCountText.Text = $"{selectedCount} fonti selezionate";
        var state = selectedCount != usableCount ? $"{usableCount} utilizzabili · {selectedCount - usableCount} non utilizzabili" : _draftSources != _initialSources ? "Modifiche da applicare" : "La selezione comprende tutte le categorie";
        SourcesFeedbackText.Text = _feedback ?? state;
        ApplyButton.IsEnabled = _draftSources != _initialSources;
        if (resetScroll) SourcesScrollViewer.ScrollToHome();
    }

    private void SetVisible(bool selected)
    {
        foreach (var source in _visibleSources)
        {
            if (selected && source.IsSelectable) _draftSources |= source.Source;
            else if (!selected) _draftSources &= ~source.Source;
        }
        _feedback = null;
        RefreshViews();
    }

    private async Task ConfigureSourceAsync(MuseumSources source)
    {
        if (_openingSettings) return;
        _openingSettings = true;
        try
        {
            var settings = new SettingsDialog();
            settings.Opened += (_, _) => settings.FindControl<TextBox>(source switch
            {
                MuseumSources.Smithsonian => "SmithsonianApiKeyBox", MuseumSources.Europeana => "EuropeanaApiKeyBox", _ => "HarvardApiKeyBox"
            })?.Focus();
            await settings.ShowDialog(this);
            MuseumClient.Configure(SettingsStore.Load());
            _feedback = null;
            RefreshViews();
        }
        catch (Exception exception) { _feedback = $"Impossibile aprire le impostazioni: {exception.Message}"; RefreshViews(); }
        finally { _openingSettings = false; }
    }

    private void ArrangeLayout()
    {
        var compact = (Bounds.Width > 0 ? Bounds.Width : Width) < 520;
        if (_compact == compact) return;
        _compact = compact;
        CategoriesNavigator.IsVisible = !compact;
        CategoryPickerHost.IsVisible = compact;
        SourcesMainGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "145,*");
        SourcesMainGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,*" : "*");
        Grid.SetColumn(SourcesResultsPanel, compact ? 0 : 1); Grid.SetRow(SourcesResultsPanel, compact ? 1 : 0);
        SourcesFooterGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "*,Auto");
        SourcesFooterGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
        Grid.SetColumn(SourcesFooterActions, compact ? 0 : 1); Grid.SetRow(SourcesFooterActions, compact ? 1 : 0);
        SourcesFooterActions.Margin = new Thickness(0, compact ? 12 : 0, 0, 0);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { SourcesSearchBox.Focus(); e.Handled = true; }
    }

    private void Apply()
    {
        if (_draftSources == _initialSources) return;
        SelectedSources = _draftSources;
        SelectionConfirmed = true;
        Close(SelectedSources);
    }
}
