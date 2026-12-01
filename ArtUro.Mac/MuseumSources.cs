namespace AtelierIndexDesktop;

[Flags]
internal enum MuseumSources
{
    None = 0,
    ArtInstituteChicago = 1 << 0,
    Smk = 1 << 1,
    Cleveland = 1 << 2,
    Metropolitan = 1 << 3,
    NgaWashington = 1 << 4,
    YaleLux = 1 << 5,
    Getty = 1 << 6,
    Rijksmuseum = 1 << 7,
    Smithsonian = 1 << 8,
    Europeana = 1 << 9,
    Harvard = 1 << 10,
    OpenverseCollections = 1 << 11,
    Gallica = 1 << 12,
    Moma = 1 << 13,
    ChicagoCatalog = 1 << 14,
    Gcd = 1 << 15,
    LibraryOfCongress = 1 << 16,
    ArchiveOrg = 1 << 17,
    Meisterdrucke = 1 << 18,
    Berlin = 1 << 19,
    All = ArtInstituteChicago | Smk | Cleveland | Metropolitan | NgaWashington | YaleLux | Getty | Rijksmuseum |
        Smithsonian | Europeana | Harvard | OpenverseCollections | Gallica | Moma | ChicagoCatalog | Gcd | LibraryOfCongress | ArchiveOrg | Meisterdrucke | Berlin
}

internal sealed record MuseumSourceDescriptor(MuseumSources Source, string Name, string ShortCode, string Notes);

internal static class MuseumSourceCatalog
{
    public static readonly (MuseumSources Value, string Name, string Detail, bool Available)[] Entries =
    new (MuseumSources Value, string Name, string Detail, bool Available)[]
    {
        (MuseumSources.ArtInstituteChicago, "Art Institute of Chicago", "API open access · IIIF", true),
        (MuseumSources.Smk, "SMK — National Gallery of Denmark", "API open access · IIIF", true),
        (MuseumSources.Cleveland, "Cleveland Museum of Art", "API open access · file master", true),
        (MuseumSources.Metropolitan, "The Metropolitan Museum of Art", "API pubblica · immagini Public Domain", true),
        (MuseumSources.NgaWashington, "National Gallery of Art, Washington", "Indice locale ufficiale · primo download circa 220 MB", true),
        (MuseumSources.YaleLux, "Yale open collections (LUX)", "Autore strutturato · manifesti IIIF e TIFF master", true),
        (MuseumSources.Getty, "J. Paul Getty Museum", "SPARQL · Linked Art · verifica CC0 su oggetto e immagine", true),
        (MuseumSources.Rijksmuseum, "Rijksmuseum", "Search API · Linked Art · IIIF", true),
        (MuseumSources.Berlin, ExpandedCatalogClient.BerlinName, "Sammlungen Online · immagini con licenza aperta", true),
        (MuseumSources.Smithsonian, "Smithsonian Open Access", "CC0 · richiede chiave gratuita api.data.gov", true),
        (MuseumSources.Europeana, "Europeana", "Aggregatore europeo · richiede chiave gratuita", true),
        (MuseumSources.Harvard, "Harvard Art Museums", "Open access · richiede chiave gratuita", true),
        (MuseumSources.OpenverseCollections, "Openverse — altre collezioni", "Nuovo · immagini CC0 / PDM / CC BY / BY-SA", true),
        (MuseumSources.Gallica, "Gallica / BnF", "Nuovo · illustrazione e libri · consulta alla fonte", true),
        (MuseumSources.Moma, "MoMA — catalogo", "Nuovo · solo schede · primo download ~73 MB", true),
        (MuseumSources.ChicagoCatalog, "Chicago — catalogo non open access", "Nuovo · moderno/contemporaneo · solo schede", true),
        (MuseumSources.Gcd, "Grand Comics Database", "Nuovo · crediti fumetti · richiede Opera / serie", true),
        (MuseumSources.ArchiveOrg, "Internet Archive (Fumetti & BD)", "API open access · Albi, riviste e tavole · Nessuna chiave", true),
        (MuseumSources.Meisterdrucke, "Meisterdrucke", "Riproduzioni d'arte · anteprime HD 1260px", true),
        (MuseumSources.LibraryOfCongress, "Library of Congress", "Non attivo · accesso API bloccato (HTTP 403)", false)
    }
    .Where(entry => MuseumClient.WithoutSuspendedSources(entry.Value) != MuseumSources.None)
    .ToArray();

    public static IReadOnlyList<MuseumSourceDescriptor> Descriptors => Entries
        .Select(e => new MuseumSourceDescriptor(e.Value, e.Name, e.Value.ToString(), e.Detail))
        .ToList();

    public static string CacheKey(MuseumSources sources) => $"museums:catalogs-v3:{(int)sources}";

    public static MuseumSources NewQuickSources => MuseumClient.WithoutSuspendedSources(
        MuseumSources.OpenverseCollections | MuseumSources.Gallica | MuseumSources.ChicagoCatalog |
        MuseumSources.ArchiveOrg | MuseumSources.Meisterdrucke);

    public static int Count(MuseumSources sources) => Entries.Count(entry => IsSelectable(entry.Value) && sources.HasFlag(entry.Value));

    public static MuseumSources Available => Entries
        .Where(entry => IsSelectable(entry.Value))
        .Aggregate(MuseumSources.None, (current, entry) => current | entry.Value);

    public static bool IsSelectable(MuseumSources source) => source switch
    {
        MuseumSources.Smithsonian => MuseumClient.HasSmithsonianApiKey,
        MuseumSources.Europeana => MuseumClient.HasEuropeanaApiKey,
        MuseumSources.Harvard => MuseumClient.HasHarvardApiKey,
        _ => Entries.Any(entry => entry.Value == source && entry.Available)
    };

    public static MuseumSources Default =>
        MuseumSources.ArtInstituteChicago | MuseumSources.Smk | MuseumSources.Cleveland |
        MuseumSources.Metropolitan | MuseumSources.YaleLux | MuseumSources.Berlin | NewQuickSources;
}
