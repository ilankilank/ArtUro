using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtelierIndexDesktop.Dialogs;

public partial class DownloadQueueDialog : Window
{
    private enum QueueFilter { All, Active, Failed, Completed }
    private readonly Func<string> _getDownloadFolder;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly ObservableCollection<QueueItemViewModel> _visibleItems = [];
    private readonly Dictionary<Guid, QueueItemViewModel> _itemsById = [];
    private QueueFilter _currentFilter;
    private volatile bool _isDirty = true;
    private bool _subscribed;
    private int _refreshQueued;

    public sealed class QueueItemViewModel : INotifyPropertyChanged
    {
        private DownloadQueueItem _item;
        internal QueueItemViewModel(DownloadQueueItem item) => _item = item;
        public event PropertyChangedEventHandler? PropertyChanged;
        public Guid Id => _item.Id;
        public string Title => string.IsNullOrWhiteSpace(_item.Title) ? "Opera senza titolo" : _item.Title;
        public string Metadata => string.Join(" · ", new[] { _item.Artist, _item.Provider }.Where(value => !string.IsNullOrWhiteSpace(value)));
        public bool HasMetadata => !string.IsNullOrEmpty(Metadata);
        public int ProgressValue => _item.ProgressPercent ?? 0;
        public bool HasProgress => _item.Status == DownloadQueueStatus.Downloading && _item.ProgressPercent.HasValue;
        public bool HasError => _item.Status == DownloadQueueStatus.Failed;
        public string ErrorMessage => string.IsNullOrWhiteSpace(_item.Error) ? "Il download non è riuscito. Puoi riprovare." : _item.Error;
        public bool CanRetry => HasError;
        public bool CanRemove => _item.Status != DownloadQueueStatus.Downloading;
        public string RemoveHint => CanRemove ? "Rimuovi dalla coda; conserva l'immagine scaricata" : "Metti prima in pausa la coda per rimuovere questo download";
        public string StatusLabel => _item.Status switch
        {
            DownloadQueueStatus.Downloading => _item.ProgressPercent is int percent ? $"In download · {percent}%" : "In download · avanzamento non disponibile",
            DownloadQueueStatus.Pending => "In attesa",
            DownloadQueueStatus.Paused => "In pausa",
            DownloadQueueStatus.Completed => "Completato",
            _ => "Da riprovare"
        };
        public IBrush StatusBrush => AvaloniaThemeManager.Brush(_item.Status is DownloadQueueStatus.Downloading or DownloadQueueStatus.Failed ? "VermilionBrush" : _item.Status == DownloadQueueStatus.Completed ? "InkBrush" : "TextMutedBrush");
        public Geometry StatusGeometry => _item.Status switch
        {
            DownloadQueueStatus.Downloading => DownloadGlyph,
            DownloadQueueStatus.Paused => PauseGlyph,
            DownloadQueueStatus.Completed => CompleteGlyph,
            DownloadQueueStatus.Failed => ErrorGlyph,
            _ => WaitingGlyph
        };
        private static readonly Geometry DownloadGlyph = Geometry.Parse("M12,3 L12,15 M6,9 L12,15 L18,9 M3,16 L3,21 L21,21 L21,16");
        internal static readonly Geometry PauseGlyph = Geometry.Parse("M7,3 L7,21 M17,3 L17,21");
        internal static readonly Geometry ResumeGlyph = Geometry.Parse("M6,3 L21,12 L6,21 Z");
        private static readonly Geometry CompleteGlyph = Geometry.Parse("M3,12 L9,18 L21,5");
        private static readonly Geometry ErrorGlyph = Geometry.Parse("M12,2 L23,21 L1,21 Z M12,8 L12,14 M12,17 L12,18");
        private static readonly Geometry WaitingGlyph = Geometry.Parse("M12,2 A10,10 0 1 1 11.99,2 M12,6 L12,12 L16,14");

        internal void Update(DownloadQueueItem item)
        {
            var changed = _item.Title != item.Title || _item.Artist != item.Artist || _item.Provider != item.Provider ||
                _item.Status != item.Status || _item.ProgressPercent != item.ProgressPercent || _item.Error != item.Error;
            _item = item;
            if (changed) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public DownloadQueueDialog() : this(() => "") { }

    public DownloadQueueDialog(Func<string> getDownloadFolder)
    {
        InitializeComponent();
        _getDownloadFolder = getDownloadFolder;
        QueueListBox.ItemsSource = _visibleItems;
        OpenFolderButton.Click += (_, _) => OpenFolder();
        RetryFailedButton.Click += (_, _) => ManageQueue(DownloadQueueManager.RetryFailed);
        ClearFailedButton.Click += (_, _) => ManageQueue(() => DownloadQueueManager.ClearFailed());
        ClearCompletedButton.Click += (_, _) => ManageQueue(DownloadQueueManager.ClearCompleted);
        AddHandler(KeyDownEvent, OnManagementKeyDown, RoutingStrategies.Tunnel);
        QueueManagementPanel.AddHandler(KeyDownEvent, OnManagementKeyDown, RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) => { if (_isDirty) RefreshList(); };
        SizeChanged += (_, _) => OpenFolderText.IsVisible = Bounds.Width >= 480;
        Loaded += (_, _) =>
        {
            if (!_subscribed) { DownloadQueueManager.QueueChanged += OnQueueChanged; _subscribed = true; }
            RefreshList();
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            if (_subscribed) DownloadQueueManager.QueueChanged -= OnQueueChanged;
            _subscribed = false;
            _timer.Stop();
        };
    }

    private void ManageQueue(Action action)
    {
        ManageButton.Flyout?.Hide();
        action();
        RefreshList();
        ManageButton.Focus();
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        _isDirty = true;
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (_subscribed && IsVisible && _isDirty) RefreshList();
        });
    }

    private void OnManagementKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || ManageButton.Flyout?.IsOpen != true) return;
        ManageButton.Flyout.Hide();
        ManageButton.Focus();
        e.Handled = true;
    }

    private void OnFilterClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _currentFilter = tag switch { "Active" => QueueFilter.Active, "Failed" => QueueFilter.Failed, "Completed" => QueueFilter.Completed, _ => QueueFilter.All };
        RefreshList();
    }

    private void OnPauseResumeClicked(object? sender, RoutedEventArgs e)
    {
        if (DownloadQueueManager.IsPaused) DownloadQueueManager.Resume(); else DownloadQueueManager.Pause();
        RefreshList();
    }

    internal void RefreshList()
    {
        // Clear before taking the snapshot so an event during rendering schedules another refresh.
        _isDirty = false;
        var items = DownloadQueueManager.Snapshot();
        var activeCount = items.Count(IsActiveEntry);
        var failedCount = items.Count(item => item.Status == DownloadQueueStatus.Failed);
        var completedCount = items.Count(item => item.Status == DownloadQueueStatus.Completed);
        var paused = DownloadQueueManager.IsPaused;
        FilterAllButton.Content = $"Tutti ({items.Count})";
        FilterActiveButton.Content = $"Attivi ({activeCount})";
        FilterFailedButton.Content = $"Con errori ({failedCount})";
        FilterCompletedButton.Content = $"Completati ({completedCount})";
        foreach (var button in new[] { FilterAllButton, FilterActiveButton, FilterFailedButton, FilterCompletedButton })
            button.Classes.Set("active", button.Tag?.ToString() == _currentFilter.ToString());
        PauseResumeText.Text = paused ? "Riprendi" : "Pausa";
        PauseResumeGlyph.Data = paused ? QueueItemViewModel.ResumeGlyph : QueueItemViewModel.PauseGlyph;
        Avalonia.Automation.AutomationProperties.SetName(PauseResumeButton, paused ? "Riprendi la coda" : "Metti in pausa la coda");
        PauseResumeButton.IsEnabled = activeCount > 0;
        QueueSummaryText.Text = items.Count == 0 ? "Le opere da scaricare compariranno qui." :
            $"{items.Count} in coda · {activeCount} attivi · {failedCount} con errori" + (paused && activeCount > 0 ? " · coda in pausa" : "");
        RetryFailedButton.IsEnabled = ClearFailedButton.IsEnabled = failedCount > 0;
        ClearCompletedButton.IsEnabled = completedCount > 0;

        var desired = new List<QueueItemViewModel>();
        var existingIds = new HashSet<Guid>();
        foreach (var item in items)
        {
            existingIds.Add(item.Id);
            if (!_itemsById.TryGetValue(item.Id, out var row)) _itemsById[item.Id] = row = new QueueItemViewModel(item);
            else row.Update(item);
            if (_currentFilter switch
                {
                    QueueFilter.Active => IsActiveEntry(item),
                    QueueFilter.Failed => item.Status == DownloadQueueStatus.Failed,
                    QueueFilter.Completed => item.Status == DownloadQueueStatus.Completed,
                    _ => true
                }) desired.Add(row);
        }
        foreach (var id in _itemsById.Keys.Where(id => !existingIds.Contains(id)).ToArray()) _itemsById.Remove(id);

        // Retain row instances and the ItemsSource: progress changes must not rebuild containers,
        // steal keyboard focus or reset the virtualized list's selection and scroll position.
        var desiredIds = desired.Select(row => row.Id).ToHashSet();
        for (var index = _visibleItems.Count - 1; index >= 0; index--)
            if (!desiredIds.Contains(_visibleItems[index].Id)) _visibleItems.RemoveAt(index);
        for (var index = 0; index < desired.Count; index++)
        {
            if (index < _visibleItems.Count && ReferenceEquals(_visibleItems[index], desired[index])) continue;
            var oldIndex = _visibleItems.IndexOf(desired[index]);
            if (oldIndex >= 0) _visibleItems.Move(oldIndex, index); else _visibleItems.Insert(index, desired[index]);
        }
        EmptyQueuePanel.IsVisible = desired.Count == 0;
        EmptyQueueTitle.Text = _currentFilter switch { QueueFilter.Active => "Nessun download attivo", QueueFilter.Failed => "Nessun errore", QueueFilter.Completed => "Nessun download completato", _ => "La coda è vuota" };
        EmptyQueueDescription.Text = _currentFilter switch { QueueFilter.Failed => "I download che richiedono un nuovo tentativo compariranno qui.", QueueFilter.Completed => "Le opere scaricate compariranno qui.", QueueFilter.Active => "I download in corso, in attesa e in pausa compariranno qui.", _ => "Scegli un'opera da scaricare per iniziare." };
    }

    private static bool IsActiveEntry(DownloadQueueItem item) => item.Status is DownloadQueueStatus.Downloading or DownloadQueueStatus.Pending or DownloadQueueStatus.Paused;

    private void OnRetryItemClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id }) { DownloadQueueManager.RetryItem(id); RefreshList(); }
    }

    private void OnRemoveItemClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id }) { DownloadQueueManager.Remove(id); RefreshList(); }
    }

    private void OpenFolder()
    {
        var folder = _getDownloadFolder();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ArtUro");
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch { }
    }
}
