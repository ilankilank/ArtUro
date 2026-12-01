using System.Globalization;
using System.Text;
using Avalonia.Media;

namespace AtelierIndexDesktop;

internal sealed record CuratedArtist(string Name, bool LikelyOpenOriginals, IReadOnlyList<string> Aliases);

internal sealed record ArtisticPath(
    string Id,
    string Title,
    string Description,
    Color Color,
    bool IsMovement,
    string GuidePath,
    IReadOnlyList<CuratedArtist> Artists);

internal static class ArtistPathCatalog
{
    public static IReadOnlyList<ArtisticPath> Paths { get; } =
    [
        new(
            "symbolism",
            "Sogno, mito e pittura simbolista",
            "Visione interiore, allegoria, mito e inquietudine simbolista europea.",
            Color.FromArgb(255, 91, 72, 128),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/simbolismo_pittura_guida_completa.md",
            [
                A("Mikhail Vrubel", true, "Vrubel", "Mikhail Aleksandrovich Vrubel"),
                A("Jacek Malczewski", true, "Malczewski"),
                A("Gustave Moreau", true),
                A("Odilon Redon", true),
                A("Arnold Böcklin", true, "Arnold Bocklin"),
                A("Edward Burne-Jones", true, "Burne-Jones"),
                A("Fernand Khnopff", true)
            ]),
        new(
            "symbol-atlas",
            "Atlante dei simboli e archetipi",
            "Trattato iconologico, miti classici, simbologia sacra e figure primordiali.",
            Color.FromArgb(255, 110, 68, 120),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/atlante_guida_completa_simbolismo_arte_archetipi_iconologia.md",
            [
                A("Gustave Moreau", true),
                A("Odilon Redon", true),
                A("Arnold Böcklin", true, "Arnold Bocklin"),
                A("Fernand Khnopff", true),
                A("Dante Gabriel Rossetti", true),
                A("William Blake", true)
            ]),
        new(
            "belgian-symbolism",
            "Simbolismo belga: silenzio e città morta",
            "L'enigma di Bruges, il silenzio metafisico, le chimere e l'androgino ermetico.",
            Color.FromArgb(255, 68, 85, 115),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/simbolismo_belga_citta_morta_silenzio.md",
            [
                A("Fernand Khnopff", true),
                A("Léon Spilliaert", true, "Leon Spilliaert"),
                A("Xavier Mellery", true),
                A("William Degouve de Nuncques", true, "Degouve de Nuncques"),
                A("Jean Delville", true),
                A("George Minne", true)
            ]),
        new(
            "black-symbolism",
            "Simbolismo nero e tanatologia decadente",
            "Solipsismo, chimere, tanatologia, sensualità oscura e l'inconscio fin de siècle.",
            Color.FromArgb(255, 70, 50, 75),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/simbolismo_nero_belgio_est_solipsismo_chimere_guida_completa.md",
            [
                A("Fernand Khnopff", true),
                A("Léon Spilliaert", true, "Leon Spilliaert"),
                A("Félicien Rops", true, "Felicien Rops"),
                A("Alfred Kubin", true),
                A("Sascha Schneider", true),
                A("Max Klinger", true)
            ]),
        new(
            "slavic-symbolism",
            "Sinfonia mistica slavo-baltica",
            "Sinestesia musicale, misticismo cosmico, folklore e mitologia dell'Est europeo.",
            Color.FromArgb(255, 55, 80, 110),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/simbolismo_slavo_baltico_sinfonia_mistica.md",
            [
                A("Mikhail Vrubel", true, "Vrubel"),
                A("Mikalojus Konstantinas Čiurlionis", true, "Ciurlionis", "M. K. Ciurlionis"),
                A("Jacek Malczewski", true),
                A("Nicholas Roerich", true, "Nikolai Roerich"),
                A("Stanisław Wyspiański", true, "Stanislaw Wyspianski"),
                A("Ferdynand Ruszczyc", true)
            ]),
        new(
            "orientalism",
            "Oriente: viaggio e immaginario",
            "Luce mediterranea, architettura islamica, mercati e rigore etnografico.",
            Color.FromArgb(255, 182, 78, 43),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/orientalismo_viaggio_immaginario_guida_completa.md",
            [
                A("Alberto Pasini", true, "Pasini", "A. Pasini"),
                A("Jean-Léon Gérôme", true, "Jean-Leon Gerome", "Gerome"),
                A("Ludwig Deutsch", true, "Deutsch"),
                A("Rudolf Ernst", true),
                A("Edwin Lord Weeks", true),
                A("Gustav Bauernfeind", true),
                A("Frederick Arthur Bridgman", true, "Frederick Bridgman"),
                A("Osman Hamdi Bey", true, "Osman Hamdi")
            ]),
        new(
            "poetic-coasts",
            "Mare e costa poetica litoranea",
            "Scogliere di Normandia, Bretagna selvaggia, sintesi giapponizzante e decorazione.",
            Color.FromArgb(255, 48, 119, 130),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/mare_costa_poetica_paesaggio_litoraneo.md",
            [
                A("Jean Francis Auburtin", true, "Francis Auburtin", "Auburtin"),
                A("Claude Monet", true, "Monet"),
                A("Henri Rivière", true, "Henri Riviere"),
                A("Charles Cottet", true),
                A("Maurice Denis", true)
            ]),
        new(
            "romantic-sublime",
            "Romanticismo e poetica del Sublime",
            "La vertigine dell'infinito, la tempesta, la notte cosmica e l'eroismo romantico.",
            Color.FromArgb(255, 45, 75, 110),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/romanticismo_sublime_guida_completa.md",
            [
                A("Caspar David Friedrich", true, "C. D. Friedrich", "Friedrich"),
                A("Joseph Mallord William Turner", true, "William Turner", "J. M. W. Turner"),
                A("John Martin", true),
                A("William Blake", true),
                A("Johann Heinrich Füssli", true, "Henry Fuseli", "Fussli"),
                A("Théodore Géricault", true, "Gericault")
            ]),
        new(
            "shadow-alchemy",
            "Alchimia dell'ombra e notturno scientifico",
            "La fiamma, il chiaroscuro tenebrista, la luce scientifica e il mistero notturno.",
            Color.FromArgb(255, 160, 90, 40),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/alchimia_ombra_notturno_scientifico_fiamma_guida_completa.md",
            [
                A("Georges de La Tour", true, "La Tour"),
                A("Adam Elsheimer", true),
                A("Joseph Wright of Derby", true, "Wright of Derby"),
                A("Godfried Schalcken", true),
                A("Matthias Stom", true, "Stomer"),
                A("Rembrandt van Rijn", true, "Rembrandt")
            ]),
        new(
            "nightmare-architecture",
            "L'architettura dell'incubo e i labirinti",
            "Carceri d'invenzione piranesiane, rovine apocalittiche e spazi impossibili.",
            Color.FromArgb(255, 85, 75, 70),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/architettura_incubo_piranesi_rovine_labirinti_guida_completa.md",
            [
                A("Giovanni Battista Piranesi", true, "Piranesi", "G. B. Piranesi"),
                A("Monsù Desiderio", true, "Monsu Desiderio", "François de Nomé"),
                A("Charles Meryon", true),
                A("Étienne-Louis Boullée", true, "Boullee"),
                A("François Schuiten", false, "Schuiten")
            ]),
        new(
            "catastrophe-geological-sublime",
            "Estetica della catastrofe e sublime geologico",
            "Apocalissi bibliche, vulcani in eruzione, diluvi e l'immensità delle ere geologiche.",
            Color.FromArgb(255, 145, 60, 50),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/estetica_catastrofe_apocalisse_sublime_geologico_guida_completa.md",
            [
                A("John Martin", true),
                A("Francis Danby", true),
                A("Thomas Cole", true),
                A("Joseph Mallord William Turner", true, "Turner"),
                A("Karl Bryullov", true, "Brullov"),
                A("Frederic Edwin Church", true, "Frederic Church")
            ]),
        new(
            "arctic-sublime",
            "Sublime artico e panteismo nordico",
            "Ghiacci perenni, aurore boreali, solitudine iperborea e miti del Kalevala.",
            Color.FromArgb(255, 60, 110, 130),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/sublime_artico_iperborea_panteismo_nordico_guida_completa.md",
            [
                A("Caspar David Friedrich", true, "Friedrich"),
                A("Akseli Gallen-Kallela", true, "Gallen-Kallela"),
                A("Peder Balke", true),
                A("Theodor Kittelsen", true, "Kittelsen"),
                A("John Bauer", true, "Bauer"),
                A("William Bradford", true),
                A("Giovanni Segantini", true, "Segantini")
            ]),
        new(
            "spectral-tonalism",
            "Tonalismo spettrale e notturno americano",
            "Luce crepuscolare, boschi incantati e tonalismo misterioso d'Oltreoceano.",
            Color.FromArgb(255, 70, 80, 65),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/tonalismo_spettrale_notturno_americano.md",
            [
                A("Albert Pinkham Ryder", true, "Ryder"),
                A("Ralph Albert Blakelock", true, "Blakelock"),
                A("George Inness", true),
                A("James Abbott McNeill Whistler", true, "Whistler"),
                A("Leon Dabo", true)
            ]),
        new(
            "landscape-new-world",
            "Paesaggio, scienza e identità nel Nuovo Mondo",
            "La maestosità delle Ande, le vallate del Messico e la natura incontaminata americana.",
            Color.FromArgb(255, 76, 116, 139),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/paesaggio_scienza_identita_nuovo_mondo_guida_completa.md",
            [
                A("José María Velasco", true, "Jose Maria Velasco", "Velasco"),
                A("Eugenio Landesio", true),
                A("Frederic Edwin Church", true, "Frederic Church"),
                A("Thomas Cole", true),
                A("Rafael Troya", true),
                A("Francisco Oller", true)
            ]),
        new(
            "flesh-slaughterhouse",
            "La carne, il macello e la materia",
            "Dalla fisiologia barocca all'urlo espressionista: Rembrandt, Soutine e Bacon.",
            Color.FromArgb(255, 135, 45, 45),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/carne_macello_pieta_materia_rembrandt_soutine_guida_completa.md",
            [
                A("Rembrandt van Rijn", true, "Rembrandt"),
                A("Chaïm Soutine", true, "Chaim Soutine", "Soutine"),
                A("Annibale Carracci", true),
                A("Honoré Daumier", true, "Honore Daumier"),
                A("Francis Bacon", false, "Bacon")
            ]),
        new(
            "non-finito-sculpture",
            "L'estetica del non finito: dall'idea alla tela",
            "Il blocco non finito, l'incompiuto michelangiolesco, Rodin, Medardo Rosso e Cézanne.",
            Color.FromArgb(255, 120, 100, 80),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/estetica_non_finito_dall_idea_alla_tela_aperta_guida_completa.md",
            [
                A("Michelangelo Buonarroti", true, "Michelangelo"),
                A("Tiziano Vecellio", true, "Tiziano"),
                A("Leonardo da Vinci", true, "Leonardo"),
                A("Paul Cézanne", true, "Paul Cezanne", "Cezanne"),
                A("Auguste Rodin", true, "Rodin"),
                A("Medardo Rosso", true)
            ]),
        new(
            "macchia-to-pixel",
            "Dalla macchia al pixel e pixel art",
            "La discretizzazione ottica dai Macchiaioli e Pointillisme a Chuck Close, Invader ed eBoy.",
            Color.FromArgb(255, 50, 105, 120),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/estetica_non_finito_parte_2_dalla_macchia_al_pixel_pixel_art.md",
            [
                A("Giovanni Fattori", true, "Fattori"),
                A("Claude Monet", true, "Monet"),
                A("Georges Seurat", true, "Seurat"),
                A("Paul Signac", true, "Signac"),
                A("Chuck Close", false),
                A("Invader", false),
                A("eBoy", false)
            ]),
        new(
            "visual-atom-light",
            "La frazione dell'atomo visivo e la luce",
            "La rivoluzione scientifica della luce: Pointillisme, Divisionismo e contrasto simultaneo.",
            Color.FromArgb(255, 140, 115, 45),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/frazione_atomo_visivo_evoluzione_luce_moderna_guida_completa.md",
            [
                A("Georges Seurat", true, "Seurat"),
                A("Paul Signac", true, "Signac"),
                A("Camille Pissarro", true, "Pissarro"),
                A("Giuseppe Pellizza da Volpedo", true, "Pellizza da Volpedo"),
                A("Gaetano Previati", true),
                A("Giacomo Balla", false)
            ]),
        new(
            "monstrous-grotesque",
            "L'inconscio mostruoso e il grottesco",
            "Demoni, capricci satirici, tentazioni e l'inquietudine della maschera.",
            Color.FromArgb(255, 100, 45, 60),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/inconscio_mostruoso_capriccio_maschera_grottesca_guida_completa.md",
            [
                A("Hieronymus Bosch", true, "Bosch"),
                A("Francisco Goya", true, "Goya"),
                A("James Ensor", true, "Ensor"),
                A("Jacques Callot", true, "Callot"),
                A("Odilon Redon", true),
                A("Alfred Kubin", true)
            ]),
        new(
            "cuvier-paleontology",
            "Georges Cuvier e la paleontologia nell'arte",
            "La riscoperta dei mondi perduti, i dinosauri monumentali e l'estetica paleoartistica.",
            Color.FromArgb(255, 105, 95, 65),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/influenza_georges_cuvier_paleontologia_arte_figurativa.md",
            [
                A("Benjamin Waterhouse Hawkins", true, "Waterhouse Hawkins"),
                A("Charles R. Knight", true, "Charles Knight"),
                A("Édouard Riou", true, "Edouard Riou"),
                A("John Martin", true),
                A("Zdeněk Burian", false, "Zdenek Burian")
            ]),
        new(
            "chivalric-myth",
            "Il mito cavalleresco e la fuga industriale",
            "Artù, Santo Graal, dame cortesi e nostalgia medievale contro le fabbriche.",
            Color.FromArgb(255, 130, 85, 55),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/mito_cavalleresco_fuga_modernita_industriale_guida_completa.md",
            [
                A("Edward Burne-Jones", true, "Burne-Jones"),
                A("Dante Gabriel Rossetti", true, "Rossetti"),
                A("William Morris", true),
                A("John William Waterhouse", true, "Waterhouse"),
                A("Frank Dicksee", true),
                A("Howard Pyle", true)
            ]),
        new(
            "invisible-pioneers",
            "Le pioniere dell'invisibile: astrazione spirituale",
            "La genesi dell'astrattismo medianico, la teosofia e la geometria sacra femminile.",
            Color.FromArgb(255, 85, 65, 115),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/pioniere_invisibile_astrazione_spirituale.md",
            [
                A("Hilma af Klint", true, "af Klint"),
                A("Georgiana Houghton", true),
                A("Emma Kunz", false),
                A("Agnes Pelton", false),
                A("Olga Fröbe-Kapteyn", false, "Frobe-Kapteyn")
            ]),
        new(
            "expressionism",
            "Espressionismo ed esistenzialismo visivo",
            "L'urlo interiore, Die Brücke, Der Blaue Reiter e la tragedia dell'uomo moderno.",
            Color.FromArgb(255, 160, 50, 45),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/espressionismo_visivo_guida_completa.md",
            [
                A("Edvard Munch", true, "Munch"),
                A("Ernst Ludwig Kirchner", true, "Kirchner"),
                A("Emil Nolde", true, "Nolde"),
                A("Egon Schiele", true, "Schiele"),
                A("James Ensor", true, "Ensor"),
                A("Max Beckmann", false, "Beckmann"),
                A("Otto Dix", false, "Dix")
            ]),
        new(
            "metaphysics-surrealism",
            "Metafisica, Dada e Surrealismo",
            "Piazze d'Italia desolate, l'enigma del manichino, il sogno e l'inconscio freudiano.",
            Color.FromArgb(255, 60, 95, 105),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/metafisica_dada_surrealismo_guida_completa.md",
            [
                A("Giorgio de Chirico", false, "De Chirico"),
                A("Alberto Savinio", false),
                A("Max Ernst", false),
                A("René Magritte", false, "Rene Magritte", "Magritte"),
                A("Salvador Dalí", false, "Salvador Dali", "Dali"),
                A("Yves Tanguy", false),
                A("Paul Delvaux", false)
            ]),
        new(
            "new-objectivity-surgical",
            "Nuova Oggettività e sguardo chirurgico",
            "Il verismo impietoso di Weimar, la denuncia sociale e la precisione millimetrica.",
            Color.FromArgb(255, 80, 90, 85),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/nuova_oggettivita_realismo_magico_sguardo_chirurgico_guida_completa.md",
            [
                A("Otto Dix", false, "Dix"),
                A("George Grosz", false, "Grosz"),
                A("Christian Schad", false, "Schad"),
                A("Rudolf Schlichter", false),
                A("Alexander Kanoldt", false),
                A("Georg Schrimpf", false)
            ]),
        new(
            "magic-realism-weimar",
            "Il Realismo Magico di Weimar",
            "L'incanto immobile, la quiete inquietante, l'architettura industriale e la solitudine.",
            Color.FromArgb(255, 90, 105, 95),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/realismo_magico_nuova_oggettivita_weimar.md",
            [
                A("Franz Radziwill", false, "Radziwill"),
                A("Georg Schrimpf", false, "Schrimpf"),
                A("Alexander Kanoldt", false),
                A("Carl Grossberg", false),
                A("Anton Räderscheidt", false, "Raderscheidt"),
                A("Herbert Böttger", false, "Bottger")
            ]),
        new(
            "female-surrealism-mexico",
            "Surrealismo magico femminile in Messico",
            "Alchimia domestica, cosmologia indigena, misticismo e pittura dell'inconscio.",
            Color.FromArgb(255, 135, 60, 90),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/surrealismo_magico_femminile_messico.md",
            [
                A("Remedios Varo", false, "Varo"),
                A("Leonora Carrington", false, "Carrington"),
                A("Frida Kahlo", false, "Kahlo"),
                A("Alice Rahon", false),
                A("Bridget Tichenor", false),
                A("María Izquierdo", false, "Maria Izquierdo")
            ]),
        new(
            "black-surrealism-bohemia",
            "Surrealismo nero e alchimia boema",
            "Il gruppo surrealista di Praga: erotismo d'ombra, marionette alchemiche e collage nero.",
            Color.FromArgb(255, 65, 55, 75),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/surrealismo_nero_alchimia_boema.md",
            [
                A("Toyen", false, "Marie Cerminova"),
                A("Jindřich Štyrský", false, "Jindrich Styrsky", "Styrsky"),
                A("Josef Šíma", false, "Josef Sima", "Sima"),
                A("Jan Švankmajer", false, "Jan Svankmajer", "Svankmajer"),
                A("Mikuláš Medek", false, "Mikulas Medek"),
                A("František Janoušek", false, "Frantisek Janousek")
            ]),
        new(
            "pompeii-frescoes",
            "Gli affreschi di Pompei ed Ercolano",
            "I quattro stili della pittura parietale romana, architetture prospettiche e miti antichi.",
            Color.FromArgb(255, 165, 75, 45),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/affreschi_pompei_quattro_stili_archeologia_pittura_romana.md",
            [
                A("Maestro dei Misteri di Pompei", true, "Villa dei Misteri"),
                A("Pittori di Ercolano e Stabiae", true)
            ]),
        new(
            "golden-age",
            "Età d'oro dell'illustrazione",
            "Fiabe incantate, gift book di lusso, acquerello virtuoso e immaginario vittoriano.",
            Color.FromArgb(255, 181, 116, 43),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/epoca_oro_illustrazione_guida_completa.md",
            [
                A("Arthur Rackham", true, "Rackham"),
                A("Edmund Dulac", true, "Dulac"),
                A("Kay Nielsen", false),
                A("Ivan Bilibin", true, "Bilibin"),
                A("Warwick Goble", true),
                A("Jessie M. King", true, "Jessie Marion King")
            ]),
        new(
            "fantastic-engraving-mannerism",
            "Incisione fantastica del Manierismo e Seicento",
            "Bizzarrie grafiche, mostri barocchi, gobbi satirici e grottesche incisioni all'acquaforte.",
            Color.FromArgb(255, 95, 80, 65),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/incisione_fantastica_manierismo_seicento.md",
            [
                A("Jacques Callot", true, "Callot"),
                A("Hendrick Goltzius", true, "Goltzius"),
                A("Jan Saenredam", true),
                A("Stefano della Bella", true),
                A("Giovanni Battista Bracelli", true, "Bracelli")
            ]),
        new(
            "prb-early-days",
            "La Confraternita dei Preraffaelliti (PRB)",
            "Fedeltà assoluta alla natura, colori luminosi, purezza morale e rivoluzione ottica.",
            Color.FromArgb(255, 125, 55, 60),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/preraffaelliti_prima_ora_rivoluzione_ottica.md",
            [
                A("John Everett Millais", true, "Millais"),
                A("Dante Gabriel Rossetti", true, "Rossetti"),
                A("William Holman Hunt", true, "Holman Hunt"),
                A("Ford Madox Brown", true),
                A("Arthur Hughes", true)
            ]),
        new(
            "fairytale-rediscovery",
            "La riscoperta della fiaba e folklore europeo",
            "Dai fratelli Grimm e Andersen alle illustrazioni di Bauer, Kittelsen e Bilibin.",
            Color.FromArgb(255, 62, 112, 91),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/riscoperta_fiaba_700_800_illustratori_golden_age_disney_biancaneve.md",
            [
                A("John Bauer", true, "Bauer"),
                A("Theodor Kittelsen", true, "Kittelsen"),
                A("Ivan Bilibin", true, "Bilibin"),
                A("Arthur Rackham", true, "Rackham"),
                A("Moritz von Schwind", true),
                A("Walter Crane", true)
            ]),
        new(
            "woodcut-wordless-novel",
            "Xilografia d'avanguardia e romanzo senza parole",
            "Il bianco e nero espressionista, la narrazione muta per immagini e la forza del legno.",
            Color.FromArgb(255, 50, 50, 50),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/xilografia_avanguardia_romanzo_senza_parole.md",
            [
                A("Frans Masereel", false, "Masereel"),
                A("Lynd Ward", false),
                A("Félix Vallotton", true, "Felix Vallotton", "Vallotton"),
                A("Otto Nückel", false, "Nuckel"),
                A("Helena Bochořáková-Dittrichová", false, "Bochorakova")
            ]),
        new(
            "visionary-comics",
            "Fantascienza visionaria e Métal Hurlant",
            "Mondi alieni, barocco spaziale, la tavola esplosa e la rivoluzione della Nona Arte.",
            Color.FromArgb(255, 53, 94, 103),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/fantascienza_visionaria_metal_hurlant_fumetto_arte.md",
            [
                A("Mœbius", false, "Moebius", "Jean Giraud"),
                A("Philippe Druillet", false, "Druillet"),
                A("Jean-Claude Mézières", false, "Jean-Claude Mezieres", "Mezieres"),
                A("Enki Bilal", false, "Bilal"),
                A("François Schuiten", false, "Francois Schuiten", "Schuiten"),
                A("Richard Corben", false, "Corben"),
                A("Caza", false, "Philippe Caza")
            ]),
        new(
            "art-nouveau-line",
            "Linea ornamentale e Art Nouveau grafica",
            "Arabesco floreale, coup de fouet, japonisme e rivoluzione dell'illustrazione moderna.",
            Color.FromArgb(255, 136, 112, 49),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/linea_ornamentale_japonisme_art_nouveau_guida_completa.md",
            [
                A("Aubrey Beardsley", true, "Beardsley"),
                A("Alphonse Mucha", true, "Mucha"),
                A("Walter Crane", true),
                A("Jessie M. King", true, "Jessie Marion King"),
                A("Koloman Moser", true)
            ]),
        new(
            "ukiyo-e-floating-world",
            "Ukiyo-e: il mondo fluttuante",
            "Xilografia Edo-Meiji, paesaggi seriali del Tokaido, maestri del kabuki e visioni spettrali.",
            Color.FromArgb(255, 184, 61, 39),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/ukiyo_e_immaginario_fluttuante_edo_meiji_guida_completa.md",
            [
                A("Katsushika Hokusai", true, "Hokusai"),
                A("Utagawa Hiroshige", true, "Hiroshige", "Ando Hiroshige"),
                A("Kitagawa Utamaro", true, "Utamaro"),
                A("Utagawa Kuniyoshi", true, "Kuniyoshi"),
                A("Tsukioka Yoshitoshi", true, "Yoshitoshi", "Taiso Yoshitoshi")
            ]),
        new(
            "empty-room-quietism",
            "La stanza vuota e l'intimismo del silenzio",
            "Architettura domestica, figure di spalle, luce cinerea del Nord e meditazione sul vuoto.",
            Color.FromArgb(255, 108, 114, 122),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/poetica_stanza_vuota_hammershoi_intimismo_silenzio.md",
            [
                A("Vilhelm Hammershøi", true, "Hammershoi", "Hammershøi", "Vilhelm Hammershoi"),
                A("Carl Holsøe", true, "Carl Holsoe", "Holsoe", "Holsøe"),
                A("Peter Ilsted", true, "Ilsted", "Peter Vilhelm Ilsted"),
                A("Édouard Vuillard", true, "Edouard Vuillard", "Vuillard"),
                A("Xavier Mellery", true, "Mellery")
            ]),
        new(
            "tenebrism-caravaggesque",
            "Caravaggismo e teatralità della tenebra",
            "Chiaroscuro drammatico, raggio di grazia, carne martoriata e diffusione europea del tenebrismo.",
            Color.FromArgb(255, 142, 40, 32),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/teatralita_tenebra_caravaggismo_tenebrismo_europeo.md",
            [
                A("Caravaggio", true, "Michelangelo Merisi", "Merisi da Caravaggio"),
                A("Artemisia Gentileschi", true, "Gentileschi"),
                A("Jusepe de Ribera", true, "Ribera", "Lo Spagnoletto"),
                A("Georges de La Tour", true, "La Tour", "Georges de Latour"),
                A("Gerrit van Honthorst", true, "Honthorst", "Gherardo delle Notti"),
                A("Mattia Preti", true, "Preti", "Il Cavalier Calabrese")
            ]),
        new(
            "natural-forms-living-geometry",
            "Forme viventi e geometria della natura",
            "Dalla Wunderkammer a Ernst Haeckel: metamorfosi botaniche, cattedrali biologiche e micrografia.",
            Color.FromArgb(255, 46, 117, 89),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/forme_natura_geometrie_viventi_merian_haeckel_blossfeldt.md",
            [
                A("Ernst Haeckel", true, "Haeckel"),
                A("Maria Sibylla Merian", true, "Sibylla Merian", "Merian"),
                A("John James Audubon", true, "Audubon", "J. J. Audubon"),
                A("Pierre-Joseph Redouté", true, "Redoute", "Pierre Joseph Redoute"),
                A("Karl Blossfeldt", true, "Blossfeldt")
            ]),
        new(
            "alpine-light-divisionism",
            "Luce alpina e divisionismo panteista",
            "Luce d'alta quota dell'Engadina, tecnica divisa filamentosa, maternità cosmica e simbolismo alpino.",
            Color.FromArgb(255, 62, 138, 148),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/luce_alpina_divisionismo_panteismo_segantini_previati.md",
            [
                A("Giovanni Segantini", true, "Segantini"),
                A("Gaetano Previati", true, "Previati"),
                A("Angelo Morbelli", true, "Morbelli"),
                A("Emilio Longoni", true, "Longoni"),
                A("Vittore Grubicy de Dragon", true, "Grubicy", "Vittore Grubicy")
            ]),
        new(
            "golden-age-delft-light",
            "La luce di Delft e la quiete olandese",
            "Johannes Vermeer, Pieter de Hooch e la pittura di genere: camera ottica, lapislazzuli e armonia borghese.",
            Color.FromArgb(255, 41, 86, 142),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/epoca_oro_delft_vermeer_geometria_quiete_olanda.md",
            [
                A("Johannes Vermeer", true, "Vermeer", "Jan Vermeer"),
                A("Pieter de Hooch", true, "De Hooch", "Pieter de Hoogh"),
                A("Gerard ter Borch", true, "Ter Borch", "Terborch"),
                A("Jan Steen", true, "Steen"),
                A("Gabriel Metsu", true, "Metsu")
            ]),
        new(
            "barbizon-forest-plein-air",
            "La scuola di Barbizon e il plein air",
            "Dalla foresta di Fontainebleau alla nascita del paesaggio moderno: querce secolari, paludi e poesia contadina.",
            Color.FromArgb(255, 102, 118, 54),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/scuola_barbizon_foresta_fontainebleau_nascita_plein_air.md",
            [
                A("Camille Corot", true, "Jean-Baptiste-Camille Corot", "Corot"),
                A("Théodore Rousseau", true, "Theodore Rousseau", "Rousseau di Barbizon"),
                A("Jean-François Millet", true, "Jean-Francois Millet", "Millet"),
                A("Charles-François Daubigny", true, "Daubigny", "Charles-Francois Daubigny"),
                A("Narcisse Diaz de la Peña", true, "Diaz de la Pena", "Diaz")
            ]),
        new(
            "mannerism-artifice-grace",
            "Artificio, capriccio e grazia manierista",
            "Crisi dell'armonia rinascimentale: figura serpentinata, colori dissonanti, teste composte e ascesi mistica.",
            Color.FromArgb(255, 158, 62, 108),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/artificio_manierismo_linea_serpentinata_capriccio_el_greco.md",
            [
                A("Jacopo Pontormo", true, "Pontormo", "Jacopo Carucci"),
                A("Rosso Fiorentino", true, "Il Rosso Fiorentino", "Giovan Battista di Jacopo"),
                A("Parmigianino", true, "Francesco Mazzola", "Il Parmigianino"),
                A("Giuseppe Arcimboldo", true, "Arcimboldo", "Arcimboldi"),
                A("El Greco", true, "Domenikos Theotokopoulos", "Theotokopoulos")
            ]),
        new(
            "aivazovsky-slavic-luminism",
            "Onde di cristallo e luminismo slavo",
            "Le tempeste del Mar Nero di Aivazovsky, le lune fosforescenti di Kuindzhi e il paesaggio lirico di Levitan.",
            Color.FromArgb(255, 34, 122, 138),
            false,
            "01_Percorsi_Tematici_e_Sintesi/02_Romanticismo_e_Sublime/onde_cristallo_notturni_steppa_aivazovsky_kuindzhi_levitan.md",
            [
                A("Ivan Aivazovsky", true, "Aivazovsky", "Hovhannes Aivazian", "Ajvazovskij"),
                A("Arkhip Kuindzhi", true, "Kuindzhi", "Archip Kuindzi"),
                A("Isaak Levitan", true, "Levitan", "Isaak Ilyich Levitan"),
                A("Ivan Shishkin", true, "Shishkin", "Ivan Ivanovich Shishkin"),
                A("Alexei Savrasov", true, "Savrasov", "Aleksej Savrasov")
            ]),
        new(
            "gold-ground-giotto-trecento",
            "Dal fondo oro a Giotto: l'alba dell'uomo",
            "Dalla luce incorruttibile bizantina alla gravità corporea e all'affetto umano: la rivoluzione del Trecento toscano.",
            Color.FromArgb(255, 196, 142, 38),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/oro_eternita_risveglio_uomo_giotto_duccio_simone_martini.md",
            [
                A("Giotto", true, "Giotto di Bondone"),
                A("Duccio di Buoninsegna", true, "Duccio"),
                A("Simone Martini", true, "Martini"),
                A("Pietro Lorenzetti", true, "Lorenzetti"),
                A("Cimabue", true, "Cenni di Pepo")
            ]),
        new(
            "early-flemish-primitives",
            "I primitivi fiamminghi e la pittura a olio",
            "L'Ars Nova dei Paesi Bassi: velature a olio, specchio convesso, simbolismo celato e micrografia del divino.",
            Color.FromArgb(255, 148, 36, 46),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/primitivi_fiamminghi_olio_specchio_dettaglio_van_eyck_memling.md",
            [
                A("Jan van Eyck", true, "Van Eyck", "Johannes de Eyck"),
                A("Rogier van der Weyden", true, "Van der Weyden", "Rogier de la Pasture"),
                A("Hans Memling", true, "Memling", "Memlinc"),
                A("Robert Campin", true, "Campin", "Maestro di Flémalle", "Maestro di Flemalle"),
                A("Petrus Christus", true, "Christus")
            ]),
        new(
            "humanist-perspective-geometry",
            "La geometria della grazia e la prospettiva",
            "Piero della Francesca e la misura dell'Umanesimo: punto di fuga centrico, solidi platonici e armonia del cosmo.",
            Color.FromArgb(255, 52, 94, 128),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/geometria_grazia_piero_della_francesca_umanesimo_prospettiva.md",
            [
                A("Piero della Francesca", true, "Piero di Benedetto de' Franceschi"),
                A("Masaccio", true, "Tommaso di Ser Giovanni", "Maso di Ser Giovanni"),
                A("Andrea Mantegna", true, "Mantegna"),
                A("Antonello da Messina", true, "Antonello d'Antonio"),
                A("Paolo Uccello", true, "Paolo di Dono")
            ]),
        new(
            "international-gothic-courtly",
            "Il fasto delle corti e la fiaba tardogotica",
            "L'autunno del Medioevo: linea sinuosa a S, pastiglia dorata, cavalieri fiabeschi e naturalismo zoologico.",
            Color.FromArgb(255, 118, 64, 138),
            false,
            "01_Percorsi_Tematici_e_Sintesi/05_Illustrazione_Fiaba_e_Grafica/fasto_gotico_internazionale_pisanello_gentile_fratelli_limbourg.md",
            [
                A("Gentile da Fabriano", true, "Gentile di Niccolò di Giovanni Massi"),
                A("Pisanello", true, "Antonio Pisano", "Antonio di Puccio"),
                A("Fratelli Limbourg", true, "Limbourg", "Paul de Limbourg"),
                A("Stefano da Verona", true, "Stefano di Giovanni d'Evaristo", "Stefano da Zevio"),
                A("Sassetta", true, "Stefano di Giovanni")
            ]),
        new(
            "venetian-color-luminism",
            "Il trionfo del colore veneto e il tonalismo",
            "Dalla luce dorata lagunare di Bellini e Giorgione alla materia ardente di Tiziano e alla scena monumentale di Veronese.",
            Color.FromArgb(255, 178, 68, 38),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/trionfo_colore_veneto_giorgione_tiziano_tintoretto_bellini.md",
            [
                A("Giovanni Bellini", true, "Giambellino", "Bellini"),
                A("Giorgione", true, "Giorgio Zorzi", "Giorgio da Castelfranco"),
                A("Tiziano Vecellio", true, "Tiziano", "Titian"),
                A("Jacopo Tintoretto", true, "Tintoretto", "Jacopo Robusti"),
                A("Paolo Veronese", true, "Veronese", "Paolo Caliari")
            ]),
        new(
            "high-renaissance-harmony",
            "L'apogeo del Rinascimento: l'armonia assoluta e l'Idea",
            "Leonardo, Michelangelo e Raffaello: sfumato atmosferico, terribilità del nudo, grazia classica e la Roma di Giulio II.",
            Color.FromArgb(255, 180, 130, 60),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/apogeo_rinascimento_armonia_leonardo_michelangelo_raffaello.md",
            [
                A("Leonardo da Vinci", true, "Leonardo", "Da Vinci"),
                A("Michelangelo Buonarroti", true, "Michelangelo", "Buonarroti"),
                A("Raffaello Sanzio", true, "Raffaello", "Raphael"),
                A("Fra Bartolomeo", true, "Baccio della Porta"),
                A("Donato Bramante", true, "Bramante")
            ]),
        new(
            "northern-renaissance-durer",
            "Il Rinascimento d'Oltralpe: l'angoscia, il bulino e la Riforma",
            "Dürer, Grünewald e Holbein: incisione calcografica, l'ansia di Saturno, il Cristo piagato e l'anamorfosi diplomatica.",
            Color.FromArgb(255, 78, 92, 108),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/rinascimento_nordico_durer_cranach_holbein_grunewald.md",
            [
                A("Albrecht Dürer", true, "Albrecht Durer", "Dürer", "Durer"),
                A("Matthias Grünewald", true, "Matthias Grunewald", "Grünewald", "Grunewald"),
                A("Hans Holbein il Giovane", true, "Hans Holbein", "Holbein"),
                A("Lucas Cranach il Vecchio", true, "Lucas Cranach", "Cranach"),
                A("Albrecht Altdorfer", true, "Altdorfer")
            ]),
        new(
            "triumphal-baroque-illusionism",
            "Il Barocco trionfale: l'estasi, la gloria e l'infinito",
            "Bernini, Pietro da Cortona e Pozzo: il Bel Composto teatrale, lo sfondamento della volta celeste e la meraviglia della fede.",
            Color.FromArgb(255, 175, 115, 45),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/barocco_trionfale_estasi_volta_celeste_bernini_cortona_pozzo.md",
            [
                A("Gian Lorenzo Bernini", true, "Bernini", "Giovanni Lorenzo Bernini"),
                A("Pietro da Cortona", true, "Pietro Berrettini", "Cortona"),
                A("Andrea Pozzo", true, "Padre Pozzo", "Pozzo"),
                A("Giovan Battista Gaulli", true, "Baciccio", "Baciccia"),
                A("Annibale Carracci", true, "Carracci")
            ]),
        new(
            "rococo-fetes-galantes",
            "Il Rococò e le feste galanti: leggerezza, eros e meriggio dei Lumi",
            "Watteau, Boucher, Fragonard e Rosalba: l'invenzione della grazia, la polvere di pastello, la Commedia dell'Arte e il boudoir.",
            Color.FromArgb(255, 204, 138, 158),
            false,
            "01_Percorsi_Tematici_e_Sintesi/01_Simbolismo_e_Iconologia/rococo_feste_galanti_leggerezza_eros_watteau_boucher_fragonard.md",
            [
                A("Jean-Antoine Watteau", true, "Antoine Watteau", "Watteau"),
                A("François Boucher", true, "Francois Boucher", "Boucher"),
                A("Jean-Honoré Fragonard", true, "Jean-Honore Fragonard", "Fragonard"),
                A("Rosalba Carriera", true, "Carriera"),
                A("Jean-Siméon Chardin", true, "Jean-Simeon Chardin", "Chardin")
            ]),
        new(
            "neoclassicism-heroic-ideal",
            "Il Neoclassicismo: la virtù civica, l'antico e l'eroismo della ragione",
            "David, Canova e Ingres: Winckelmann e la nobile semplicità, il giuramento repubblicano, il marmo levigato e la linea pura.",
            Color.FromArgb(255, 120, 132, 148),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/neoclassicismo_ragione_antico_eroismo_david_canova_ingres.md",
            [
                A("Jacques-Louis David", true, "Louis David", "David"),
                A("Antonio Canova", true, "Canova"),
                A("Jean-Auguste-Dominique Ingres", true, "Jean-Auguste Dominique Ingres", "Ingres"),
                A("Anton Raphael Mengs", true, "Mengs"),
                A("Andrea Appiani", true, "Appiani")
            ]),
        new(
            "macchiaioli-tuscan-light",
            "I Macchiaioli: la luce meridiana, la macchia e il silenzio toscano",
            "Fattori, Lega e Signorini: il Caffè Michelangiolo, la tavoletta allungata, i muri bianchi assopiti e l'epica sobria del Risorgimento.",
            Color.FromArgb(255, 156, 130, 72),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/macchiaioli_verismo_luce_toscana_fattori_lega_signorini.md",
            [
                A("Giovanni Fattori", true, "Fattori"),
                A("Silvestro Lega", true, "Lega"),
                A("Telemaco Signorini", true, "Signorini"),
                A("Giuseppe Abbati", true, "Abbati"),
                A("Odoardo Borrani", true, "Borrani")
            ]),
        new(
            "impressionism-modern-life",
            "L'Impressionismo: la luce fugace, il boulevard e la vita moderna",
            "Monet, Degas, Renoir e Morisot: la mostra da Nadar del 1874, il plein air, i colori complementari, i caffè e l'Opéra.",
            Color.FromArgb(255, 82, 142, 178),
            false,
            "01_Percorsi_Tematici_e_Sintesi/03_Estetica_Teoria_e_Linguaggi_Visivi/impressionismo_luce_fugace_vita_moderna_monet_degas_renoir.md",
            [
                A("Claude Monet", true, "Monet"),
                A("Pierre-Auguste Renoir", true, "Auguste Renoir", "Renoir"),
                A("Edgar Degas", true, "Degas"),
                A("Camille Pissarro", true, "Pissarro"),
                A("Berthe Morisot", true, "Morisot"),
                A("Gustave Caillebotte", true, "Caillebotte")
            ]),
        new(
            "post-impressionism-structure-soul",
            "Il Post-Impressionismo: la scomposizione della forma e il colore interiore",
            "Van Gogh, Cézanne, Gauguin e Seurat: la scomposizione geometrica, la materia a rilievo, il puntinismo e la genesi del moderno.",
            Color.FromArgb(255, 170, 78, 120),
            false,
            "01_Percorsi_Tematici_e_Sintesi/04_Avanguardie_e_Modernismo/post_impressionismo_forma_colore_anima_van_gogh_cezanne_gauguin.md",
            [
                A("Vincent van Gogh", true, "Van Gogh", "Vincent Van Gogh"),
                A("Paul Cézanne", true, "Paul Cezanne", "Cézanne", "Cezanne"),
                A("Paul Gauguin", true, "Gauguin"),
                A("Georges Seurat", true, "Seurat"),
                A("Henri de Toulouse-Lautrec", true, "Toulouse-Lautrec", "Lautrec")
            ])
    ];

    public static IReadOnlyList<ArtisticPath> FindPaths(string artist)
    {
        var normalized = Normalize(artist);
        if (normalized.Length == 0) return [];
        return Paths.Where(path => path.Artists.Any(candidate => Matches(candidate, normalized))).ToList();
    }

    public static bool Matches(CuratedArtist artist, string query)
    {
        var normalized = Normalize(query);
        if (normalized.Length == 0) return false;
        return ArtistNames(artist).Any(name =>
        {
            var candidate = Normalize(name);
            if (candidate == normalized) return true;
            var words = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return normalized.Length >= 4 && words.Length > 1 && words[^1] == normalized;
        });
    }

    internal static string Normalize(string value)
    {
        var expanded = value
            .Replace("œ", "oe", StringComparison.OrdinalIgnoreCase)
            .Replace("æ", "ae", StringComparison.OrdinalIgnoreCase)
            .Replace('ø', 'o')
            .Replace('Ø', 'O')
            .Replace('ł', 'l')
            .Replace('Ł', 'L');
        var decomposed = expanded.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static IEnumerable<string> ArtistNames(CuratedArtist artist) => new[] { artist.Name }.Concat(artist.Aliases);

    private static CuratedArtist A(string name, bool likelyOpenOriginals, params string[] aliases) =>
        new(name, likelyOpenOriginals, aliases);
}
