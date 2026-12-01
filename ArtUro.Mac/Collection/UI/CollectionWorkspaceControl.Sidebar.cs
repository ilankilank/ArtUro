using System.Globalization;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Services;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using SidebarPath = Avalonia.Controls.Shapes.Path;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl
{
    private bool _collectionSectionInitialized;
    private bool _includeArchiveSubfolders = true;
    private bool IncludeArchiveSubfolders => CollectionPaths.IsProviderPath(_selectedArchivePrefix) || _includeArchiveSubfolders;

    private void ReloadScopedSidebarTags()
    {
        var scoped = !string.IsNullOrWhiteSpace(_selectedArchivePrefix);
        var tags = _manager.GetTags(_selectedArchivePrefix, IncludeArchiveSubfolders);
        if (scoped && _currentTab == CollectionSectionTab.Tag)
        {
            _selectedTags.IntersectWith(tags.Select(tag => tag.NormalizedKey));
            if (_selectedTags.Count == 0) _currentTab = CollectionSectionTab.Archive;
        }
        TagFolderScopeText.Text = scoped ? "Cartella: " + ResolveArchiveDisplayName(_selectedArchivePrefix) : "Tutta la raccolta";
        ToolTip.SetTip(TagFolderScopeText, scoped ? _selectedArchivePrefix : "Tag di tutta la Raccolta");
        TagFolderOptions.IsVisible = scoped && !CollectionPaths.IsProviderPath(_selectedArchivePrefix);
        IncludeSubfoldersCheckBox.IsChecked = IncludeArchiveSubfolders;
        RenderSidebarTags(tags);
        UpdateNavStyles();
    }

    private void OnIncludeSubfoldersClicked(object? sender, RoutedEventArgs e)
    {
        _includeArchiveSubfolders = IncludeSubfoldersCheckBox.IsChecked == true;
        ReloadScopedSidebarTags();
        ReloadData();
    }

    private void InitializeCollectionSection(bool hasCollections)
    {
        if (_collectionSectionInitialized) return;
        _collectionSectionInitialized = true;
        CollectionsSectionToggle.IsChecked = hasCollections;
        OnToggleCollectionSectionClicked(this, new RoutedEventArgs());
    }

    private static Button CreateSidebarRowButton(bool selected, string name, string key)
    {
        var button = new Button { Classes = { "collection-row" }, Tag = key };
        button.Classes.Set("collection-selected", selected);
        AutomationProperties.SetName(button, name);
        return button;
    }

    private SidebarPath CreateSidebarGlyph(string key, double size = 16, string brush = "TextMutedBrush") => new()
    {
        Data = (Geometry)Resources["Sidebar" + key + "Icon"]!,
        Width = size, Height = size, Stroke = AvaloniaThemeManager.Brush(brush), StrokeThickness = 1.6,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center
    };

    private Button CreateSidebarMenuButton(string label)
    {
        var button = new Button { Content = CreateSidebarGlyph("More"), Classes = { "collection-icon", "collection-menu" } };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private Button CreateSidebarExpandButton(bool expanded, string label)
    {
        var button = new Button
        {
            Content = CreateSidebarGlyph(expanded ? "ChevronDown" : "ChevronRight", 11),
            Classes = { "collection-icon" }, Width = 22, Height = 32, Padding = new Avalonia.Thickness(5)
        };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private Grid CreateSidebarLabel(string name, int count, string icon, bool archive = false)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(archive ? "20,*" : "20,*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.Children.Add(CreateSidebarGlyph(icon, 16, archive ? "VermilionBrush" : "TextMutedBrush"));
        var title = new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var counter = new TextBlock
        {
            Text = archive ? $"{count} opere disponibili" : count.ToString(),
            FontSize = 11, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), VerticalAlignment = VerticalAlignment.Center
        };
        if (archive)
        {
            var text = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(10, 0, 0, 0), Children = { title, counter } };
            Grid.SetColumn(text, 1); grid.Children.Add(text);
        }
        else
        {
            title.Margin = new Avalonia.Thickness(10, 0, 0, 0); counter.Margin = new Avalonia.Thickness(8, 0, 0, 0);
            Grid.SetColumn(title, 1); Grid.SetColumn(counter, 2); grid.Children.AddRange([title, counter]);
        }
        return grid;
    }

    private void RenderSidebarTags(IReadOnlyCollection<CollectionTag> tags)
    {
        TagsContainer.Children.Clear();
        _tagDisplayNames.Clear();
        foreach (var tag in tags)
        {
            _tagDisplayNames[tag.NormalizedKey] = tag.Name;
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
            var title = new TextBlock { Text = tag.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var count = new TextBlock { Text = tag.ItemCount.ToString(), FontSize = 11, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), Margin = new Avalonia.Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 1); content.Children.AddRange([title, count]);
            var row = new CheckBox
            {
                Content = content, Tag = tag.NormalizedKey, Classes = { "collection-tag" },
                IsChecked = _currentTab == CollectionSectionTab.Tag && _selectedTags.Contains(tag.NormalizedKey)
            };
            AutomationProperties.SetName(row, tag.Name);
            row.Click += (_, _) => ToggleTagSelection(tag.NormalizedKey);
            var folderMenu = new MenuItem { Header = "Riunisci in cartella…" };
            folderMenu.Click += async (_, _) => await OrganizeTagFolderAsync(
                _selectedTags.Contains(tag.NormalizedKey) ? _selectedTags.ToArray() : [tag.NormalizedKey]);
            row.ContextMenu = new ContextMenu { Items = { folderMenu } };
            var countScope = string.IsNullOrWhiteSpace(_selectedArchivePrefix) ? "schede nel catalogo" : IncludeArchiveSubfolders ? "opere nella cartella e nelle sottocartelle" : "opere nella sola cartella";
            ToolTip.SetTip(row, $"{tag.Name}\n{tag.ItemCount} {countScope}. Seleziona uno o più tag; clic destro per riunire in cartella.");
            TagsContainer.Children.Add(row);
        }
        ApplySidebarTagFilter();
    }

    private void UpdateSidebarTagSelection()
    {
        var active = _currentTab == CollectionSectionTab.Tag && _selectedTags.Count > 0;
        TagActionFooter.IsVisible = active;
        foreach (var row in TagsContainer.Children.OfType<CheckBox>()) row.IsChecked = active && _selectedTags.Contains((string)row.Tag!);
        if (active)
        {
            var images = _manager.CountTagOrganizationImages(_selectedTags, _selectedArchivePrefix, IncludeArchiveSubfolders);
            SelectedTagImagesText.Text = images == 1 ? "1 immagine disponibile" : $"{images} immagini disponibili";
            OrganizeTagFolderButton.IsEnabled = images > 0 && !_organizingTagFolder;
        }
    }

    private void ClearSidebarFolderSelection()
    {
        foreach (var container in new[] { ArchivesContainer, CollectionsContainer })
            foreach (var button in container.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("collection-row")))
                button.Classes.Set("collection-selected", false);
    }

    private void ApplySidebarTagFilter()
    {
        var query = TagSearchBox.Text?.Trim() ?? "";
        ClearTagSearchButton.IsVisible = query.Length > 0;
        var matches = 0;
        foreach (var row in TagsContainer.Children.OfType<CheckBox>())
        {
            var name = _tagDisplayNames.GetValueOrDefault((string)row.Tag!, "");
            row.IsVisible = CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
            if (row.IsVisible) matches++;
        }
        EmptyTagsText.Text = TagsContainer.Children.Count == 0
            ? string.IsNullOrWhiteSpace(_selectedArchivePrefix) ? "Nessun tag nella raccolta" : "Nessun tag nella cartella selezionata"
            : "Nessun tag corrispondente";
        EmptyTagsText.IsVisible = matches == 0;
    }

    private void OnSidebarTagSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (TagsContainer is not null && EmptyTagsText is not null) ApplySidebarTagFilter();
    }

    private void OnClearTagSearchClicked(object? sender, RoutedEventArgs e) { TagSearchBox.Text = ""; TagSearchBox.Focus(); }

    private void OnToggleArchiveSectionClicked(object? sender, RoutedEventArgs e)
    {
        ArchivesContainer.IsVisible = ArchivesSectionToggle.IsChecked == true;
        ArchivesSectionChevron.Data = (Geometry)Resources[ArchivesContainer.IsVisible ? "SidebarChevronDownIcon" : "SidebarChevronRightIcon"]!;
    }

    private void OnToggleCollectionSectionClicked(object? sender, RoutedEventArgs e)
    {
        CollectionSectionBody.IsVisible = CollectionsSectionToggle.IsChecked == true;
        CollectionsSectionChevron.Data = (Geometry)Resources[CollectionSectionBody.IsVisible ? "SidebarChevronDownIcon" : "SidebarChevronRightIcon"]!;
    }
}
