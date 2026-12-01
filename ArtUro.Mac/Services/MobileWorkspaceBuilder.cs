using AtelierIndexDesktop.Collection.Services;
using AtelierIndexDesktop.Collection.UI;
using AtelierIndexDesktop.Controls;
using Avalonia.Controls;

namespace AtelierIndexDesktop.Services;

internal static class MobileWorkspaceBuilder
{
    internal static async Task<Control> BuildAsync(Action<string> report)
    {
        report("Verifica dei dati e dei ripristini…");
        await Task.Run(() => new BackupService().ApplyPendingRestore());
        MobileThemePreferences.Restore();
        report("Preparazione della Biblioteca…");
        if (App.MobilePreparationAsync is { } prepare) await prepare();
        report("Caricamento della Raccolta…");
        await Task.Run(CollectionManager.Instance.Initialize);
        report("Preparazione della ricerca…");
        await Task.Delay(20);
        var container = new MobileContainerControl();
        container.SetAppActive(false);
        var search = new MobileSearchControl();
        container.SetSearchContent(search);
        report("Preparazione dei percorsi…");
        await Task.Delay(20);
        var paths = new MobilePathsControl();
        container.SetPathsContent(paths);
        // The first essay is parsed/rendered when the Library is actually opened.
        // Building an invisible reader delayed every cold start and restoration.
        var library = new LibraryPanelControl(deferCatalog: true);
        container.SetLibraryContent(library);
        report("Preparazione delle tue immagini…");
        await Task.Delay(20);
        container.SetCollectionContent(new MobileCollectionControl());
        container.RestorePair();
        return container;
    }
}
