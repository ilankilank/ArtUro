using AtelierIndexDesktop.Services;

namespace AtelierIndexDesktop.Controls;

public partial class MobileSearchControl
{
    private bool _onlinePageLoading;
    private object? _onlineButtonBeforeSearch;

    private void ResetSearchControls()
    {
        _isSearching = _completeSearch = false;
        SearchButton.IsEnabled = InventoryButton.IsEnabled = LoadOnlineButton.IsEnabled = true;
        SearchButton.Content = "Cerca";
        InventoryButton.Content = "Download Completo";
        SearchProgressBar.IsVisible = false;
        if (_onlinePageLoading) LoadOnlineButton.Content = _onlineButtonBeforeSearch;
        _onlinePageLoading = false;
    }

    internal void FinishSearch(CancellationTokenSource operation)
    {
        if (ReferenceEquals(_searchCts, operation)) { _searchCts = null; ResetSearchControls(); }
        operation.Dispose();
    }

    internal void StopSearch()
    {
        // Detach before cancelling: an old continuation must not reset a newer
        // search, even when a remote source takes time to acknowledge cancellation.
        var operation = _searchCts;
        _searchCts = null;
        if (_completeSearch) RepertorySyncManager.Instance.Cancel();
        var choice = _artistChoice; _artistChoice = null;
        ArtistChoiceOverlay.IsVisible = false;
        choice?.TrySetCanceled();
        if (_onlinePageLoading && _onlinePagesHistory.Count > _currentOnlinePageIndex)
        {
            _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
            _displayLimit = 16;
            ApplyFiltersAndRender();
        }
        ResetSearchControls();
        StatusText.Text = "Ricerca interrotta dall'utente.";
        CountBadgeText.Text = $"{_filteredArtworks.Count:N0} di {_rawArtworks.Count:N0}";
        operation?.Cancel();
    }
}
