namespace AtelierIndexDesktop.Dialogs;

internal enum MuseumSourceGroup { All, Museums, Archives, Catalogs, Keys, Inactive }

internal sealed record MuseumSourceCategory(MuseumSourceGroup Group, string Name, int Count)
{
    public override string ToString() => $"{Name} ({Count})";
}

internal sealed record MuseumSourceInfo(MuseumSources Source, string Name, string Description, bool CatalogAvailable)
{
    public bool NeedsKey => Source is MuseumSources.Smithsonian or MuseumSources.Europeana or MuseumSources.Harvard;
    public bool IsSelectable => MuseumSourceCatalog.IsSelectable(Source);
    public MuseumSourceGroup Group => !CatalogAvailable ? MuseumSourceGroup.Inactive : NeedsKey ? MuseumSourceGroup.Keys : Source switch
    {
        MuseumSources.OpenverseCollections or MuseumSources.Gallica or MuseumSources.ArchiveOrg or MuseumSources.Meisterdrucke => MuseumSourceGroup.Archives,
        MuseumSources.Moma or MuseumSources.ChicagoCatalog or MuseumSources.Gcd => MuseumSourceGroup.Catalogs,
        _ => MuseumSourceGroup.Museums
    };
    public string State => !CatalogAvailable ? "Non attiva in ArtUro" : NeedsKey ? (IsSelectable ? "Chiave configurata" : "Chiave da impostare") : Source switch
    {
        MuseumSources.NgaWashington => "Indice locale",
        MuseumSources.Moma => "Catalogo locale",
        MuseumSources.ChicagoCatalog or MuseumSources.Gcd => "Solo schede",
        MuseumSources.Gallica => "Consultazione alla fonte",
        MuseumSources.Meisterdrucke => "Riproduzioni",
        _ => "Accesso diretto"
    };

    public static IReadOnlyList<MuseumSourceInfo> FromCatalog() => MuseumSourceCatalog.Entries.Select(entry => new MuseumSourceInfo(
        entry.Value, entry.Name, entry.Value switch
        {
            MuseumSources.ArtInstituteChicago or MuseumSources.Smk => "Immagini open access · IIIF",
            MuseumSources.Cleveland => "Immagini open access · file master",
            MuseumSources.Metropolitan => "Immagini Public Domain",
            MuseumSources.NgaWashington => "Indice ufficiale · primo download circa 220 MB",
            MuseumSources.YaleLux => "Manifesti IIIF e file TIFF master",
            MuseumSources.Getty => "Linked Art · licenza verificata per immagine",
            MuseumSources.Rijksmuseum => "Linked Art · immagini IIIF",
            MuseumSources.Berlin => "Sammlungen Online · licenza e credito per immagine",
            MuseumSources.OpenverseCollections => "Immagini CC0, PDM, CC BY e BY-SA",
            MuseumSources.Gallica => "Illustrazione e libri · consulta alla fonte",
            MuseumSources.Moma => "Solo schede · primo download circa 73 MB",
            MuseumSources.ChicagoCatalog => "Moderno e contemporaneo · solo schede",
            MuseumSources.Gcd => "Crediti dei fumetti · richiede Opera o serie",
            MuseumSources.ArchiveOrg => "Fumetti, riviste e tavole · nessuna chiave",
            MuseumSources.Meisterdrucke => "Riproduzioni d’arte · anteprime HD",
            MuseumSources.Smithsonian => "Collezioni CC0 · chiave gratuita api.data.gov",
            MuseumSources.Europeana => "Aggregatore europeo · chiave gratuita",
            MuseumSources.Harvard => "Collezioni open access · chiave gratuita",
            MuseumSources.LibraryOfCongress => "Fonte attualmente non attiva in ArtUro",
            _ => entry.Detail
        }, entry.Available)).ToList();
}
