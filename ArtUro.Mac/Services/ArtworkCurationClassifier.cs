using AtelierIndexDesktop.Collection.Services;

namespace AtelierIndexDesktop.Services;

internal enum ArtworkCurationCategory
{
    Masterpiece,       // Opere compiute e dipinti principali
    StudyOrSketch,     // Studi preparatori, disegni, bozzetti, schizzi
    DocumentaryPhoto   // Fotografie documentarie, ritratti dell'autore, tombe, monumenti, firme
}

internal static class ArtworkCurationClassifier
{
    public static ArtworkCurationCategory Classify(string title, string? provider = null, string? description = null)
    {
        var normTitle = " " + MarkdownLibraryParser.Normalize(title) + " ";
        var normDesc = !string.IsNullOrWhiteSpace(description) ? " " + MarkdownLibraryParser.Normalize(description) + " " : "";
        var combined = normTitle + normDesc;

        // 1. Tecniche d'arte e media grafici/pittorici espliciti
        // Se un'opera specifica una tecnica artistica (es. litografia, incisione, olio, tempera),
        // anche se il titolo menziona una tomba ("Das Grab meiner Mutter") o un monumento, si tratta di un'opera d'arte.
        var artMediumTerms = new[]
        {
            " lithograph ", " lithographie ", " litografia ", " litho ",
            " radierung ", " etching ", " eau-forte ", " eau forte ",
            " holzschnitt ", " woodcut ", " xilografia ", " gravure ", " incisione ",
            " aquatinta ", " aquatint ", " mezzotint ", " copperplate ", " kupferstich ",
            " oil on ", " öl auf ", " oel auf ", " huile sur ", " olio su ",
            " tempera ", " gouache ", " guazzo ",
            " watercolor ", " watercolour ", " aquarell ", " acquerello ",
            " pastel ", " pastello ", " serigraph ", " serigrafia ", " screenprint ", " silkscreen ",
            " tuschezeichnung ", " federzeichnung ", " pen and ink ", " ink and pen "
        };

        var hasArtMedium = false;
        foreach (var medium in artMediumTerms)
        {
            if (combined.Contains(medium, StringComparison.OrdinalIgnoreCase))
            {
                hasArtMedium = true;
                break;
            }
        }

        // 2. Fotografie documentarie e materiali d'archivio rigorosi
        // (es. tombe dell'artista, monumenti all'artista, autografi, ritratti fotografici, poster)
        var strictDocTerms = new[]
        {
            " photo by ", " foto di ", " photo of ",
            " grab von ", " grab des ", " grab der ", " tomb of ", " tomba di ", " grave of ",
            " sepulchre of ", " cemetery of ", " cimitero di ", " friedhof ",
            " denkmal für ", " monument to ", " monumento a ", " memorial to ",
            " bust of ", " busto di ",
            " signature ", " firma ", " unterschrift ", " autograph ", " autografo ",
            " in his studio ", " in her studio ", " nel suo studio ", " in seinem atelier ", " im atelier ",
            " plaque ", " targa commemorativa ", " gedenktafel ",
            " birthplace ", " geburtshaus ", " casa natale ",
            " death mask ", " totenmaske ", " maschera mortuaria ",
            " poster ", " manifesto ", " locandina ", " postcard ", " postkarte ", " cartolina ",
            " exhibition poster ", " ausstellungsplakat "
        };

        foreach (var term in strictDocTerms)
        {
            if (combined.Contains(term, StringComparison.OrdinalIgnoreCase))
                return ArtworkCurationCategory.DocumentaryPhoto;
        }

        // Fotografie generiche: considerate documentarie solo se non è specificata una tecnica artistica
        if (!hasArtMedium)
        {
            var generalDocTerms = new[]
            {
                " photo ", " photograph ", " photography ", " fotografia ", " fotografico ", " fotografo ",
                " grab ", " tomb ", " grave ", " tomba ", " monument ", " monumento ", " denkmal ", " memorial ",
                " bust ", " busto "
            };

            foreach (var term in generalDocTerms)
            {
                if (combined.Contains(term, StringComparison.OrdinalIgnoreCase))
                    return ArtworkCurationCategory.DocumentaryPhoto;
            }

            // Da Wikimedia Commons: foto digitali moderne o scatti da fotocamera
            if (provider?.Contains("Wikimedia", StringComparison.OrdinalIgnoreCase) == true)
            {
                if (combined.Contains(" 200", StringComparison.OrdinalIgnoreCase) ||
                    combined.Contains(" 201", StringComparison.OrdinalIgnoreCase) ||
                    combined.Contains(" 202", StringComparison.OrdinalIgnoreCase) ||
                    normTitle.Contains(" dsc ", StringComparison.OrdinalIgnoreCase) ||
                    normTitle.Contains(" img ", StringComparison.OrdinalIgnoreCase))
                {
                    return ArtworkCurationCategory.DocumentaryPhoto;
                }
            }
        }

        // 3. Studi preparatori, schizzi, bozzetti, disegni su carta
        var sketchTerms = new[]
        {
            " study ", " studio per ", " studio di ", " studio preparatorio ", " etude ", " studie ",
            " sketch ", " schizzo ", " bozzetto ", " esquisse ", " skizze ", " croquis ",
            " drawing ", " disegno ", " dessin ", " zeichnung ",
            " draft ", " bozza ", " brouillon ", " entwurf ",
            " preparatory ", " preparatorio ", " preparatoire ", " vorstudie ",
            " doodle ", " crayon ", " matita ", " carboncino ", " chalk ",
            " detail of ", " dettaglio di ", " detail d "
        };

        foreach (var term in sketchTerms)
        {
            if (combined.Contains(term, StringComparison.OrdinalIgnoreCase))
                return ArtworkCurationCategory.StudyOrSketch;
        }

        return ArtworkCurationCategory.Masterpiece;
    }

    public static string GetCategoryLabel(ArtworkCurationCategory category) => category switch
    {
        ArtworkCurationCategory.Masterpiece => "🎨 Opera Principale",
        ArtworkCurationCategory.StudyOrSketch => "✏️ Studio / Schizzo",
        ArtworkCurationCategory.DocumentaryPhoto => "📷 Foto / Documento (Da vagliare)",
        _ => "Opera"
    };
}
