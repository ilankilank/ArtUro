using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtelierIndexDesktop.Dialogs;

public partial class ArtistChoiceDialog : Window
{
    private readonly IReadOnlyList<ArtistIdentity> _identities = [];

    internal ArtistIdentity? SelectedIdentity => IdentitiesListBox.SelectedItem as ArtistIdentity;

    public ArtistChoiceDialog()
    {
        InitializeComponent();
    }

    internal ArtistChoiceDialog(string query, IReadOnlyList<ArtistIdentity> identities) : this()
    {
        _identities = identities;
        SubtitleTextBlock.Text = $"La ricerca «{query}» può indicare più persone. La scelta dell'identità esatta evita omonimi e sblocca l'inventario completo Wikidata e museale.";

        IdentitiesListBox.ItemsSource = _identities;
        if (_identities.Count > 0)
        {
            IdentitiesListBox.SelectedIndex = 0;
        }

        IdentitiesListBox.DoubleTapped += OnListDoubleTapped;
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SelectedIdentity is not null)
        {
            Close(SelectedIdentity);
        }
    }

    private void OnChooseClicked(object? sender, RoutedEventArgs e)
    {
        if (SelectedIdentity is not null)
        {
            Close(SelectedIdentity);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
