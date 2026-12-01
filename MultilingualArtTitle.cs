using System.Globalization;
using System.Text;

namespace AtelierIndexDesktop;

internal static class MultilingualArtTitle
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "al", "all", "alla", "alle", "agli", "ai", "and", "aux", "au", "avec",
        "con", "da", "dal", "dalla", "dalle", "de", "del", "dell", "della", "delle", "degli", "des", "di", "du",
        "e", "ed", "et", "en", "for", "fur", "für", "gli", "i", "il", "in", "into",
        "la", "le", "les", "lo", "mit", "nach", "nel", "nella", "nelle", "nei", "negli",
        "of", "on", "or", "ou", "per", "su", "sul", "sulla", "the", "to", "un", "una", "uno", "une", "und", "von", "with", "zu", "zur", "zum"
    };

    // Dizionario di sinonimi artistici e corrispondenze iconografiche multilingua (IT, EN, FR, DE, ES, NL)
    private static readonly Dictionary<string, string> SynonymMap = CreateSynonymMap();

    private static Dictionary<string, string> CreateSynonymMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void AddGroup(string canonical, params string[] terms)
        {
            foreach (var term in terms)
            {
                var clean = NormalizeWord(term);
                if (clean.Length > 0)
                {
                    map[clean] = canonical;
                }
            }
        }

        // Mitologia, soggetti classici e religiosi
        AddGroup("apollo", "apollo", "apollon", "apolo");
        AddGroup("carro", "carro", "car", "char", "chariot", "wagen", "kutsche", "carruaje");
        AddGroup("fuga", "fuga", "fuite", "flucht", "flight", "huida", "vlucht");
        AddGroup("egitto", "egitto", "egypte", "egypt", "agypten", "ägypten", "egipto");
        AddGroup("ruggiero", "ruggiero", "ruggero", "roger", "rogier");
        AddGroup("angelica", "angelica", "angelique", "angélique", "angelika");
        AddGroup("perseo", "perseo", "persee", "persée", "perseus");
        AddGroup("andromeda", "andromeda", "andromede", "andromède");
        AddGroup("ercole", "ercole", "hercules", "hercule", "herkules");
        AddGroup("venere", "venere", "venus", "vénus");
        AddGroup("bacco", "bacco", "bacchus", "baccho");
        AddGroup("giove", "giove", "jupiter", "zeus");
        AddGroup("dio", "dio", "god", "dieu", "gott", "dios");
        AddGroup("gesu", "gesu", "gesù", "jesus", "jésus", "cristo", "christ", "christus");
        AddGroup("madonna", "madonna", "vergine", "virgin", "vierge", "jungfrau", "virgen", "marienbild");
        AddGroup("sacrafamiglia", "sacrafamiglia", "holyfamily", "saintefamille", "heiligefamilie", "sagradafamilia");
        AddGroup("annunciazione", "annunciazione", "annunciation", "annonciation", "verkundigung", "verkündigung", "anunciacion", "anunciación");
        AddGroup("nativita", "nativita", "natività", "nativity", "nativite", "nativité", "geburt", "navidad");
        AddGroup("crocifissione", "crocifissione", "crucifixion", "kreuzigung", "crucifixion");
        AddGroup("resurrezione", "resurrezione", "risurrezione", "resurrection", "résurrection", "auferstehung", "resurreccion");
        AddGroup("pieta", "pieta", "pietà", "pieta", "lamentation", "beweinung", "piedad");

        // Generi e soggetti
        AddGroup("autoritratto", "autoritratto", "selfportrait", "autoportrait", "selbstbildnis", "selbstportrait", "autorretrato");
        AddGroup("ritratto", "ritratto", "portrait", "bildnis", "portrat", "porträt", "retrato");
        AddGroup("paesaggio", "paesaggio", "landscape", "paysage", "landschaft", "paisaje");
        AddGroup("naturamorta", "naturamorta", "stilllife", "naturemorte", "stillleben", "stilleben", "bodegon");
        AddGroup("notturno", "notturno", "nocturne", "nachtstuck", "nachtstück", "nocturno");

        // Elementi naturali e astronomici
        AddGroup("notte", "notte", "night", "nuit", "nacht", "noche");
        AddGroup("giorno", "giorno", "day", "jour", "tag", "dia", "día");
        AddGroup("sole", "sole", "sun", "soleil", "sonne", "sol");
        AddGroup("luna", "luna", "moon", "lune", "mond");
        AddGroup("stelle", "stella", "stelle", "star", "stars", "etoile", "étoile", "etoiles", "étoiles", "stern", "sterne", "estrella", "estrellas");
        AddGroup("cielo", "cielo", "sky", "ciel", "himmel");
        AddGroup("mare", "mare", "sea", "mer", "meer", "see", "mar");
        AddGroup("fiume", "fiume", "river", "riviere", "rivière", "fleuve", "fluss", "rio", "río");
        AddGroup("lago", "lago", "lake", "lac", "see");
        AddGroup("albero", "albero", "alberi", "tree", "trees", "arbre", "arbres", "baum", "baume", "bäume", "arbol", "árbol");
        AddGroup("foresta", "foresta", "bosco", "forest", "wood", "woods", "foret", "forêt", "wald", "bosque");
        AddGroup("montagna", "montagna", "monte", "mountain", "mount", "montagne", "mont", "berg", "montaña");
        AddGroup("spiaggia", "spiaggia", "beach", "plage", "strand", "playa");
        AddGroup("fiore", "fiore", "fiori", "flower", "flowers", "fleur", "fleurs", "blume", "blumen", "flor", "flores");
        AddGroup("rosa", "rosa", "rose", "rosen");
        AddGroup("papavero", "papavero", "papaveri", "poppy", "poppies", "coquelicot", "coquelicots", "mohn");
        AddGroup("vaso", "vaso", "vase", "topf");
        AddGroup("tempesta", "tempesta", "storm", "tempete", "tempête", "sturm", "gewitter", "tormenta");
        AddGroup("nuvola", "nuvola", "nuvole", "cloud", "clouds", "nuage", "nuages", "wolke", "wolken", "nube", "nubes");
        AddGroup("vento", "vento", "wind", "vent");
        AddGroup("neve", "neve", "snow", "neige", "schnee", "nieve");
        AddGroup("inverno", "inverno", "winter", "hiver", "invierno");
        AddGroup("primavera", "primavera", "spring", "printemps", "fruhling", "frühling");
        AddGroup("estate", "estate", "summer", "ete", "été", "sommer", "verano");
        AddGroup("autunno", "autunno", "autumn", "fall", "automne", "herbst", "otoño");

        // Figure umane e archetipi
        AddGroup("donna", "donna", "woman", "femme", "frau", "mujer");
        AddGroup("uomo", "uomo", "man", "homme", "mann", "hombre");
        AddGroup("bambino", "bambino", "bambina", "child", "enfant", "kind", "niño", "niña");
        AddGroup("fanciulla", "fanciulla", "ragazza", "girl", "maiden", "jeunefille", "madchen", "mädchen", "doncella");
        AddGroup("giovane", "giovane", "young", "jeune", "jung", "joven");
        AddGroup("vecchio", "vecchio", "old", "vieux", "alt", "viejo");
        AddGroup("angelo", "angelo", "angeli", "angel", "angels", "ange", "anges", "engel");
        AddGroup("demone", "demone", "devil", "demon", "diable", "teufel", "diablo");
        AddGroup("mostro", "mostro", "monster", "monstre", "ungeheuer");
        AddGroup("cavaliere", "cavaliere", "knight", "chevalier", "ritter", "caballero");
        AddGroup("morte", "morte", "death", "mort", "tod", "muerte");
        AddGroup("vita", "vita", "life", "vie", "leben", "vida");
        AddGroup("silenzio", "silenzio", "silence", "stille", "schweigen", "silencio");
        AddGroup("sogno", "sogno", "dream", "songe", "reve", "rêve", "traum", "sueño");

        // Grandi temi classici, biblici e storici
        AddGroup("giuditta", "giuditta", "judith");
        AddGroup("oloferne", "oloferne", "holofernes", "holopherne");
        AddGroup("davide", "davide", "david");
        AddGroup("golia", "golia", "goliath");
        AddGroup("salome", "salome", "salomé");
        AddGroup("susanna", "susanna", "suzanne", "susanne");
        AddGroup("bacio", "bacio", "kiss", "baiser", "kuss");
        AddGroup("danza", "danza", "dance", "danse", "tanz");
        AddGroup("ninfee", "ninfea", "ninfee", "waterlily", "waterlilies", "lily", "lilies", "nymphea", "nympheas", "nymphéas", "seerosen");
        AddGroup("cattedrale", "cattedrale", "cathedral", "cathedrale", "cathédrale", "kathedrale", "dom");
        AddGroup("bagnante", "bagnante", "bagnanti", "bather", "bathers", "baigneuse", "baigneuses", "badende");
        AddGroup("maternita", "maternita", "maternità", "maternity", "maternite", "maternité", "mutterschaft");
        AddGroup("ultimacena", "ultimacena", "cenacolo", "lastsupper", "cene", "cène", "abendmahl");

        return map;
    }

    public static string NormalizeWord(string word)
    {
        if (string.IsNullOrWhiteSpace(word)) return string.Empty;
        var normalized = word.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    public static string CanonicalConcept(string word)
    {
        var clean = NormalizeWord(word);
        if (clean.Length == 0) return string.Empty;
        if (SynonymMap.TryGetValue(clean, out var canonical)) return canonical;

        // Troncamento desinenze grammaticali o suffissi plurali comuni (IT/FR/EN/ES)
        if (clean.Length >= 5)
        {
            if (clean.EndsWith("s") && SynonymMap.TryGetValue(clean[..^1], out var c1)) return c1;
            if (clean.EndsWith("e") && SynonymMap.TryGetValue(clean[..^1], out var c2)) return c2;
            if (clean.EndsWith("i") && SynonymMap.TryGetValue(clean[..^1], out var c3)) return c3;
        }

        return clean;
    }

    public static bool TermsMatch(string termA, string termB)
    {
        if (string.IsNullOrWhiteSpace(termA) || string.IsNullOrWhiteSpace(termB)) return false;
        var normA = NormalizeWord(termA);
        var normB = NormalizeWord(termB);
        if (normA.Length == 0 || normB.Length == 0) return false;

        if (normA == normB) return true;
        if (CanonicalConcept(normA) == CanonicalConcept(normB)) return true;

        if (normA.Length >= 5 && normB.Length >= 5)
        {
            if (normA.StartsWith(normB, StringComparison.Ordinal) || normB.StartsWith(normA, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static readonly Dictionary<string, (string En, string Fr, string De)> TranslationEquivalents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["carro"] = ("chariot", "char", "wagen"),
        ["apollo"] = ("apollo", "apollon", "apollon"),
        ["fuga"] = ("flight", "fuite", "flucht"),
        ["egitto"] = ("egypt", "egypte", "agypten"),
        ["ruggiero"] = ("roger", "roger", "roger"),
        ["angelica"] = ("angelica", "angelique", "angelika"),
        ["perseo"] = ("perseus", "persee", "perseus"),
        ["andromeda"] = ("andromeda", "andromede", "andromeda"),
        ["notte"] = ("night", "nuit", "nacht"),
        ["sole"] = ("sun", "soleil", "sonne"),
        ["luna"] = ("moon", "lune", "mond"),
        ["albero"] = ("tree", "arbre", "baum"),
        ["fiore"] = ("flower", "fleur", "blume"),
        ["tempesta"] = ("storm", "tempete", "sturm"),
        ["autoritratto"] = ("self-portrait", "autoportrait", "selbstbildnis"),
        ["paesaggio"] = ("landscape", "paysage", "landschaft"),
        ["silenzio"] = ("silence", "silence", "stille"),
        ["madonna"] = ("virgin", "vierge", "jungfrau"),
        ["sacrafamiglia"] = ("holy family", "sainte famille", "heilige familie"),
        ["annunciazione"] = ("annunciation", "annonciation", "verkundigung"),
        ["nativita"] = ("nativity", "nativite", "geburt"),
        ["crocifissione"] = ("crucifixion", "crucifixion", "kreuzigung"),
        ["bambino"] = ("child", "enfant", "kind"),
        ["donna"] = ("woman", "femme", "frau"),
        ["mare"] = ("sea", "mer", "meer"),
        ["fiume"] = ("river", "riviere", "fluss"),
        ["giuditta"] = ("judith", "judith", "judith"),
        ["oloferne"] = ("holofernes", "holopherne", "holofernes"),
        ["davide"] = ("david", "david", "david"),
        ["golia"] = ("goliath", "goliath", "goliath"),
        ["bacio"] = ("kiss", "baiser", "kuss"),
        ["danza"] = ("dance", "danse", "tanz"),
        ["ninfee"] = ("water lilies", "nympheas", "seerosen"),
        ["cattedrale"] = ("cathedral", "cathedrale", "kathedrale"),
        ["bagnante"] = ("bathers", "baigneuses", "badende"),
        ["maternita"] = ("maternity", "maternite", "mutterschaft"),
    };

    public static List<string> GenerateMultilingualVariants(string title)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(title)) return results;

        var terms = ExtractSignificantTerms(title);
        if (terms.Count == 0) return results;

        var hasTrans = false;
        var enTerms = new List<string>();
        var frTerms = new List<string>();

        foreach (var t in terms)
        {
            var canonical = CanonicalConcept(t);
            if (TranslationEquivalents.TryGetValue(canonical, out var tr))
            {
                hasTrans = true;
                enTerms.Add(tr.En);
                frTerms.Add(tr.Fr);
            }
            else
            {
                enTerms.Add(t);
                frTerms.Add(t);
            }
        }

        if (hasTrans)
        {
            var enPhrase = string.Join(' ', enTerms);
            var frPhrase = string.Join(' ', frTerms);
            if (!string.Equals(enPhrase, title, StringComparison.OrdinalIgnoreCase)) results.Add(enPhrase);
            if (!string.Equals(frPhrase, title, StringComparison.OrdinalIgnoreCase) && !results.Contains(frPhrase, StringComparer.OrdinalIgnoreCase)) results.Add(frPhrase);
        }

        return results;
    }

    public static List<string> ExtractSignificantTerms(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var words = text.Split([' ', ',', '.', ';', ':', '-', '_', '(', ')', '[', ']', '«', '»', '"', '\'', '’', '‘', '`', '´', 'ʼ', 'ʻ', '/'], StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>();
        foreach (var word in words)
        {
            var clean = NormalizeWord(word);
            if (clean.Length >= 2 && !StopWords.Contains(clean))
            {
                result.Add(clean);
            }
        }
        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    public static int MatchScore(string candidateTitle, string requestedTitle, IEnumerable<string>? aliases = null)
    {
        if (string.IsNullOrWhiteSpace(candidateTitle) || string.IsNullOrWhiteSpace(requestedTitle)) return 0;

        var bestScore = EvaluateSingleMatch(candidateTitle, requestedTitle);
        if (requestedTitle.Contains('/') || requestedTitle.Contains('('))
        {
            var subParts = requestedTitle.Split(['/', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in subParts)
            {
                var cleanPart = part.Trim();
                if (cleanPart.Length >= 2)
                {
                    var partScore = EvaluateSingleMatch(candidateTitle, cleanPart);
                    if (partScore > bestScore) bestScore = partScore;
                }
            }
        }

        if (aliases is not null)
        {
            foreach (var alias in aliases)
            {
                if (string.IsNullOrWhiteSpace(alias)) continue;
                var score = EvaluateSingleMatch(candidateTitle, alias);
                if (score > bestScore) bestScore = score;
                if (bestScore >= 950) break;
            }
        }

        return bestScore;
    }

    private static int EvaluateSingleMatch(string candidateTitle, string requestedTitle)
    {
        var normCandidate = NormalizeWord(candidateTitle);
        var normRequested = NormalizeWord(requestedTitle);
        if (normCandidate.Length == 0 || normRequested.Length == 0) return 0;

        if (normCandidate.Equals(normRequested, StringComparison.Ordinal)) return 1_000;
        if (normCandidate.Contains(normRequested, StringComparison.Ordinal)) return 900;
        if (normRequested.Length >= 8 && normRequested.Contains(normCandidate, StringComparison.Ordinal)) return 760;

        var requestedTerms = ExtractSignificantTerms(requestedTitle);
        if (requestedTerms.Count == 0) return 0;

        var candidateTerms = ExtractSignificantTerms(candidateTitle);
        if (candidateTerms.Count == 0) return 0;

        var matchedCount = 0;
        foreach (var reqTerm in requestedTerms)
        {
            var reqCanonical = CanonicalConcept(reqTerm);
            var found = candidateTerms.Any(candTerm =>
            {
                if (candTerm == reqTerm) return true;
                if (CanonicalConcept(candTerm) == reqCanonical) return true;
                if (reqTerm.Length >= 5 && candTerm.Length >= 5 &&
                    (candTerm.StartsWith(reqTerm, StringComparison.Ordinal) || reqTerm.StartsWith(candTerm, StringComparison.Ordinal)))
                    return true;
                return false;
            });

            if (found) matchedCount++;
        }

        var coverage = matchedCount / (double)requestedTerms.Count;
        if (coverage >= 0.999) return 750 + Math.Min(100, matchedCount * 15);
        if (requestedTerms.Count >= 2 && coverage >= 0.5) return 450 + (int)(coverage * 150);
        if (requestedTerms.Count == 1 && matchedCount == 1) return 550;

        return 0;
    }
}
