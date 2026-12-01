using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Controls;

public partial class LibraryPanelControl
{
    private enum ReaderTextRole { Prose, List, Heading, TableHeader, TableBody, Label, Caption, Code, Marker }
    private enum ReaderSurface { Artwork, Panel, Quote, TableCell, TableRow, Code }
    private static readonly FontFamily ReaderSans = new("avares://Avalonia.Fonts.Inter/Assets#Inter");
    private readonly List<Action> _readerAppearanceActions = [];
    private string _readerStyle = "Essenziale";
    private double _readerFontSize = 17;
    private double _readerLineSpacing = 1.7;
    private int _readerLineLength = 66;
    private bool _readerPreferencesReady;
    private int _readerAppearanceRevision;
    private bool IsEssentialReader => _readerStyle == "Essenziale";

    private void InitializeReaderAppearance()
    {
        var preferences = UiPreferencesStore.Load();
        _readerStyle = preferences.LibraryReaderStyle == "Pagina" ? "Pagina" : "Essenziale";
        _readerFontSize = FiniteClamp(preferences.LibraryReaderFontSize, 16, 22, 17);
        _readerLineSpacing = FiniteClamp(preferences.LibraryReaderLineSpacing, 1.5, 1.9, 1.7);
        _readerLineLength = preferences.LibraryReaderLineLength is 58 or 66 or 74 ? preferences.LibraryReaderLineLength : 66;
        ReaderFontSizeSlider.Value = _readerFontSize;
        ReaderLineSpacingSlider.Value = _readerLineSpacing;
        ReaderLineLengthBox.SelectedIndex = _readerLineLength switch { 58 => 0, 74 => 2, _ => 1 };
        _readerPreferencesReady = true;
        ReaderPane.SizeChanged += (_, _) => UpdateReaderPageLayout();
        ReaderScrollViewer.SizeChanged += (_, _) => UpdateReaderPageLayout();
        ApplyReaderAppearance(preservePosition: false);
    }

    private static double FiniteClamp(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;

    private void OnReaderStyleClicked(object? sender, RoutedEventArgs e)
    {
        if (!_readerPreferencesReady) return;
        _readerStyle = ReferenceEquals(sender, PageReaderStyleButton) ? "Pagina" : "Essenziale";
        ApplyReaderAppearance(preservePosition: true);
        SaveReaderPreferences();
    }

    private void OnReaderFontSizeChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_readerPreferencesReady) return;
        _readerFontSize = FiniteClamp(ReaderFontSizeSlider.Value, 16, 22, 17);
        ApplyReaderAppearance(preservePosition: true);
        SaveReaderPreferences();
    }

    private void OnReaderLineSpacingChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_readerPreferencesReady) return;
        _readerLineSpacing = FiniteClamp(ReaderLineSpacingSlider.Value, 1.5, 1.9, 1.7);
        ApplyReaderAppearance(preservePosition: true);
        SaveReaderPreferences();
    }

    private void OnReaderLineLengthChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_readerPreferencesReady) return;
        _readerLineLength = ReaderLineLengthBox.SelectedIndex switch { 0 => 58, 2 => 74, _ => 66 };
        ApplyReaderAppearance(preservePosition: true);
        SaveReaderPreferences();
    }

    private void SaveReaderPreferences()
    {
        try
        {
            UiPreferencesStore.Save(UiPreferencesStore.Load() with
            {
                LibraryReaderStyle = _readerStyle, LibraryReaderFontSize = _readerFontSize,
                LibraryReaderLineSpacing = _readerLineSpacing, LibraryReaderLineLength = _readerLineLength
            });
        }
        catch (Exception error) { Trace.WriteLine($"Reader preferences: {error.Message}"); }
    }

    private void ApplyReaderAppearance(bool preservePosition)
    {
        // Keep the native controls, selection, open contents and navigation targets.
        // Anchor the viewport to the visible paragraph while its typography reflows.
        var offset = ReaderScrollViewer.Offset;
        var anchor = preservePosition ? ReaderContent.GetVisualDescendants().OfType<SelectableTextBlock>()
            .Where(text => text.IsEffectivelyVisible && text.Bounds.Height > 0)
            .Select(text => (Text: text, Point: text.TranslatePoint(default, ReaderScrollViewer)))
            .Where(item => item.Point is { } point && point.Y + item.Text.Bounds.Height > 0)
            .OrderBy(item => item.Point!.Value.Y).FirstOrDefault() : default;
        var anchorY = anchor.Point?.Y ?? 0;
        var fraction = anchor.Text is null ? 0 : Math.Clamp(-anchorY / anchor.Text.Bounds.Height, 0, 1);
        EssentialReaderStyleButton.IsChecked = IsEssentialReader;
        PageReaderStyleButton.IsChecked = !IsEssentialReader;
        ReaderFontSizeValue.Text = $"{_readerFontSize:0} px";
        ReaderLineSpacingValue.Text = _readerLineSpacing.ToString("0.##", CultureInfo.GetCultureInfo("it-IT"));
        ToolTip.SetTip(ReaderAppearanceButton, $"Aspetto del testo · {_readerStyle}");
        Classes.Set("reader-essential", IsEssentialReader);
        Classes.Set("reader-page", !IsEssentialReader);
        foreach (var action in _readerAppearanceActions) action();
        UpdateReaderPageLayout();
        var revision = ++_readerAppearanceRevision;
        if (!preservePosition) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (revision != _readerAppearanceRevision) return;
            UpdateLayout();
            if (anchor.Text is not null) EnsureReaderTargetRealized(anchor.Text);
            UpdateLayout();
            if (anchor.Text?.IsAttachedToVisualTree() == true && anchor.Text.TranslatePoint(default, ReaderScrollViewer) is { } point)
            {
                var shift = point.Y + fraction * anchor.Text.Bounds.Height - Math.Max(0, anchorY);
                ReaderScrollViewer.Offset = new Vector(0, Math.Max(0, ReaderScrollViewer.Offset.Y + shift));
            }
            else ReaderScrollViewer.Offset = offset;
            RefreshFindMatches(reset: false);
            if (_currentFindIndex >= 0 && _currentFindIndex < _findMatchElements.Count)
                _findMatchElements[_currentFindIndex].Classes.Add("library-find-current");
        }, DispatcherPriority.Loaded);
    }

    private void UpdateReaderPageLayout()
    {
        var available = ReaderPane.Bounds.Width;
        if (available <= 0) return;
        var narrow = available < 460;
        var framed = !IsEssentialReader && !narrow;
        var padding = narrow ? 20 : IsEssentialReader ? 36 : 32;
        var measure = _readerFontSize * .55 * _readerLineLength;
        var margin = framed ? 22 : 0;
        ReaderContent.MaxWidth = measure;
        ReaderContent.Spacing = 6;
        ReaderPage.HorizontalAlignment = HorizontalAlignment.Center;
        ReaderPage.Width = Math.Max(0, Math.Min(available - 2 * margin, measure + 2 * padding));
        ReaderPage.Padding = new Thickness(padding, narrow ? 24 : 30, padding, 36);
        ReaderPage.Margin = framed ? new Thickness(margin, 26, margin, 28) : default;
        ReaderPage.Background = AvaloniaThemeManager.Brush("CardBrush");
        ReaderPage.BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush");
        ReaderPage.BorderThickness = new Thickness(framed ? 1 : 0);
        ReaderPage.CornerRadius = new CornerRadius(framed ? 4 : 0);
        ReaderScrollViewer.Background = ReaderPane.Background = AvaloniaThemeManager.Brush(framed ? "PaperBrush" : "CardBrush");
    }

    private void RegisterReaderText(TextBlock text, ReaderTextRole role = ReaderTextRole.Prose, int level = 0)
    {
        if (role == ReaderTextRole.Heading) text.Classes.Add("reader-heading");
        RegisterReaderAppearance(() =>
        {
            text.FontFamily = role == ReaderTextRole.Code ? new FontFamily("Consolas,Menlo,Courier New,monospace")
                : role is ReaderTextRole.Heading or ReaderTextRole.Label or ReaderTextRole.Caption or ReaderTextRole.Marker or ReaderTextRole.TableHeader or ReaderTextRole.TableBody || IsEssentialReader
                    ? ReaderSans : AvaloniaThemeManager.EditorialSerif;
            text.FontSize = role switch
            {
                ReaderTextRole.Heading => _readerFontSize * (level switch { 1 => 1.65, 2 => 1.25, 3 => 1.1, _ => 1 }),
                ReaderTextRole.Label or ReaderTextRole.Caption => Math.Max(12, _readerFontSize - 4),
                ReaderTextRole.TableHeader or ReaderTextRole.TableBody => _readerFontSize - 1.5,
                ReaderTextRole.Code => _readerFontSize - 2,
                _ => _readerFontSize
            };
            text.LineHeight = text.FontSize * (role is ReaderTextRole.Heading or ReaderTextRole.Label or ReaderTextRole.Caption ? 1.4 : _readerLineSpacing);
            text.Foreground = AvaloniaThemeManager.Brush(role switch
            {
                ReaderTextRole.Heading => IsEssentialReader || level >= 3 ? "ReaderHeadingBrush" : "InkBrush",
                ReaderTextRole.TableHeader or ReaderTextRole.Label or ReaderTextRole.Marker => "ReaderHeadingBrush",
                ReaderTextRole.Caption => "TextMutedBrush",
                _ => "InkBrush"
            });
            if (role == ReaderTextRole.Heading)
            {
                text.FontWeight = level == 1 ? FontWeight.Medium : FontWeight.SemiBold;
                text.Margin = new Thickness(0, level == 1 ? 6 : 22, 0, level == 1 ? 18 : 12);
            }
            else if (role == ReaderTextRole.Prose) text.Margin = new Thickness(0, 0, 0, 14);
            else if (role == ReaderTextRole.List) text.Margin = new Thickness(0, 0, 0, 6);
        });
    }

    private void RegisterReaderInline(Run run, TextBlock owner, bool bold)
    {
        if (bold) RegisterReaderAppearance(() =>
        {
            if (IsEssentialReader && !owner.Classes.Contains("reader-heading")) run.Foreground = AvaloniaThemeManager.Brush("ReaderEmphasisBrush");
            else run.ClearValue(TextElement.ForegroundProperty);
        });
    }

    private void RegisterReaderLink(TextBlock link, TextBlock owner) => RegisterReaderAppearance(() =>
    {
        link.FontFamily = owner.FontFamily;
        link.FontSize = owner.FontSize;
        link.Foreground = AvaloniaThemeManager.Brush("ReaderHeadingBrush");
    });

    private void RegisterReaderAppearance(Action action)
    {
        _readerAppearanceActions.Add(action);
        action();
    }

    private void RegisterReaderSurface(Border border, ReaderSurface surface, bool shaded = false) => RegisterReaderAppearance(() =>
    {
        border.BorderBrush = AvaloniaThemeManager.Brush(surface is ReaderSurface.Artwork or ReaderSurface.Quote ? "ReaderHeadingBrush" : "BorderSubtleBrush");
        border.Background = AvaloniaThemeManager.Brush(surface == ReaderSurface.Code || !IsEssentialReader && (surface == ReaderSurface.Panel || surface == ReaderSurface.TableCell && shaded) ? "ReaderPanelBrush" : "CardBrush");
        border.CornerRadius = new CornerRadius(IsEssentialReader || surface == ReaderSurface.Quote ? 0 : 6);
        border.BorderThickness = surface switch
        {
            ReaderSurface.Artwork => IsEssentialReader ? new Thickness(2, 0, 0, 0) : new Thickness(3, 1, 1, 1),
            ReaderSurface.Quote => new Thickness(2, 0, 0, 0),
            ReaderSurface.Panel => IsEssentialReader ? new Thickness(0, 1, 0, 0) : new Thickness(1),
            ReaderSurface.TableCell or ReaderSurface.TableRow => IsEssentialReader ? new Thickness(0, 0, 0, 1) : new Thickness(1),
            _ => new Thickness(1)
        };
        border.Padding = surface switch
        {
            ReaderSurface.Artwork => new Thickness(IsEssentialReader ? 20 : 22, 16),
            ReaderSurface.Quote => new Thickness(22, 8, 0, 8),
            ReaderSurface.Panel => new Thickness(16, 16),
            ReaderSurface.TableCell => new Thickness(12, 14),
            _ => new Thickness(16, 14)
        };
    });
}
