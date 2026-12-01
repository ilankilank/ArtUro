using SkiaSharp;

namespace AtelierIndexDesktop.Themes;

public static class ArtworkPaletteExtractor
{
    public static CustomTheme? ExtractThemeFromImage(string imagePath, string artworkTitle, string artworkArtist, int? seed = null, bool? forceDark = null)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath)) return null;

        try
        {
            using var stream = File.OpenRead(imagePath);
            using var original = SKBitmap.Decode(stream);
            if (original is null) return null;
            return ExtractTheme(original, artworkTitle, artworkArtist, imagePath, seed, forceDark);
        }
        catch
        {
            return null;
        }
    }

    public static CustomTheme? ExtractTheme(
        SKBitmap original, 
        string artworkTitle, 
        string artworkArtist, 
        string imagePath = "", 
        int? seed = null, 
        bool? forceDark = null)
    {
        if (original is null) return null;

        try
        {
            const int targetW = 100;
            const int targetH = 100;
            using var small = original.Resize(new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul), SKSamplingOptions.Default);
            if (small is null) return null;

            // 1. Campionamento pixel ignorando trasparenze e bordi scanner estremi
            var pixels = new List<SKColor>(targetW * targetH);
            for (int y = 0; y < small.Height; y++)
            {
                for (int x = 0; x < small.Width; x++)
                {
                    var c = small.GetPixel(x, y);
                    if (c.Alpha < 128) continue;
                    c.ToHsl(out _, out float s, out float l);
                    // Ignora bordi scansione bianchi puri o bande nere cinema
                    if (l > 96 && s < 8) continue;
                    if (l < 4) continue;
                    pixels.Add(c);
                }
            }

            if (pixels.Count < 20)
            {
                for (int y = 0; y < small.Height; y++)
                    for (int x = 0; x < small.Width; x++)
                    {
                        var c = small.GetPixel(x, y);
                        if (c.Alpha >= 128) pixels.Add(c);
                    }
            }

            if (pixels.Count == 0) return null;

            // 2. K-Means++ con fattore casuale organico per esplorare sfumature diverse dell'opera
            const int K = 5;
            var centroids = new List<SKColor>(K);
            var rnd = seed.HasValue ? new Random(seed.Value) : new Random();
            centroids.Add(pixels[rnd.Next(pixels.Count)]);

            while (centroids.Count < K)
            {
                double bestDist = -1.0;
                SKColor candidate = pixels[0];
                int step = Math.Max(1, pixels.Count / 300);
                for (int i = 0; i < pixels.Count; i += step)
                {
                    var p = pixels[i];
                    double minDist = centroids.Min(c => DistSq(p, c));
                    // Perturbazione probabilistica per scoprire sfumature ed accenti rari
                    double weightedDist = minDist * (0.80 + rnd.NextDouble() * 0.40);
                    if (weightedDist > bestDist)
                    {
                        bestDist = weightedDist;
                        candidate = p;
                    }
                }
                centroids.Add(candidate);
            }

            // 8 iterazioni di Lloyd
            var clusters = new List<SKColor>[K];
            for (int iter = 0; iter < 8; iter++)
            {
                for (int c = 0; c < K; c++) clusters[c] = [];
                foreach (var p in pixels)
                {
                    int closest = 0;
                    double minD = double.MaxValue;
                    for (int c = 0; c < K; c++)
                    {
                        double d = DistSq(p, centroids[c]);
                        if (d < minD) { minD = d; closest = c; }
                    }
                    clusters[closest].Add(p);
                }
                for (int c = 0; c < K; c++)
                {
                    if (clusters[c].Count > 0)
                    {
                        int r = (int)clusters[c].Average(px => px.Red);
                        int g = (int)clusters[c].Average(px => px.Green);
                        int b = (int)clusters[c].Average(px => px.Blue);
                        centroids[c] = new SKColor((byte)r, (byte)g, (byte)b);
                    }
                }
            }

            // 3. Ordina i 5 colori della palette dal più cromaticamente vivace al più tenue
            var sortedPalette = centroids
                .OrderByDescending(c =>
                {
                    c.ToHsl(out _, out float s, out float l);
                    return s * (1.0f - MathF.Abs(l - 50f) / 50f);
                })
                .ToList();

            var paletteHex = sortedPalette.Select(Hex).ToList();

            // 4. Classifica i centroidi per luminanza e per vivacità
            var byLum = centroids
                .OrderBy(c => { c.ToHsl(out _, out _, out float l); return l; })
                .ToList();

            float avgLit = pixels.Average(px => { px.ToHsl(out _, out _, out float l); return l; });

            // 5. Scelta dell'Atmosfera con ampia libertà espressiva
            bool isDark;
            string atmosphereName;
            double roll = rnd.NextDouble();

            if (forceDark.HasValue)
            {
                isDark = forceDark.Value;
                atmosphereName = isDark ? "Notturno" : (roll < 0.45 ? "Carta d'Autore" : "Luminoso");
            }
            else
            {
                if (avgLit < 45f)
                {
                    if (roll < 0.55) { isDark = true; atmosphereName = "Notturno"; }
                    else if (roll < 0.80) { isDark = false; atmosphereName = "Carta d'Autore"; }
                    else { isDark = false; atmosphereName = "Luminoso"; }
                }
                else
                {
                    if (roll < 0.32) { isDark = true; atmosphereName = "Notturno"; }
                    else if (roll < 0.62) { isDark = false; atmosphereName = "Carta d'Autore"; }
                    else { isDark = false; atmosphereName = "Luminoso"; }
                }
            }

            // 6. Selezione libera e variegata dei centroidi per i diversi ruoli dell'interfaccia
            // Accento: uno dei colori più vivaci
            int accentIdx = rnd.NextDouble() < 0.70 ? 0 : Math.Min(1, sortedPalette.Count - 1);
            var accentCentroid = sortedPalette[accentIdx];

            // Testata (Header): grande libertà! Può pescare dai toni saturi, medi o profondi dell'opera
            var headerCandidatePool = centroids
                .OrderByDescending(c =>
                {
                    c.ToHsl(out _, out float s, out float l);
                    return s * 0.8f + (100f - MathF.Abs(l - 38f)) * 0.4f + (float)(rnd.NextDouble() * 35.0);
                })
                .ToList();
            var headerCentroid = headerCandidatePool[0];

            // Scheda (Card) e Sfondo (Paper): pescano da centroidi distinti per dare carattere cromatico autentico
            var cardCentroid = isDark
                ? byLum[Math.Clamp(rnd.Next(1, 4), 0, byLum.Count - 1)]
                : sortedPalette[rnd.Next(0, Math.Min(4, sortedPalette.Count))];

            var paperCentroid = isDark
                ? byLum[Math.Clamp(rnd.Next(0, 2), 0, byLum.Count - 1)]
                : byLum[Math.Clamp(rnd.Next(2, 5), 0, byLum.Count - 1)];

            var inkCentroid = isDark ? byLum[^1] : byLum[0];

            string defaultName = !string.IsNullOrWhiteSpace(artworkTitle)
                ? artworkTitle.Trim()
                : (!string.IsNullOrWhiteSpace(artworkArtist) ? $"Opera di {artworkArtist.Trim()}" : "Stile da Opera");

            var theme = new CustomTheme
            {
                Name = defaultName,
                SourceArtworkTitle = artworkTitle ?? string.Empty,
                SourceArtworkArtist = artworkArtist ?? string.Empty,
                SourceImagePath = imagePath ?? string.Empty,
                CreatedAt = DateTime.UtcNow,
                ExtractedPalette = paletteHex,
                IsDarkTheme = isDark,
                AtmosphereName = atmosphereName
            };

            SynthesizeFreeThemeTokens(theme, accentCentroid, headerCentroid, cardCentroid, paperCentroid, inkCentroid, isDark, atmosphereName, rnd);
            return theme;
        }
        catch
        {
            return null;
        }
    }

    public static void RecalibrateThemeWithAccent(CustomTheme theme, string newAccentHex)
    {
        if (string.IsNullOrWhiteSpace(newAccentHex)) return;
        if (!SKColor.TryParse(newAccentHex, out var rawAccent)) return;

        // Mantiene intatti Testata, Scheda, Sfondo e Testo; aggiorna esclusivamente l'Accento e i suoi derivatidiretti
        rawAccent.ToHsl(out float aH, out float aS, out float aL);
        float clampedLit = Math.Clamp(aL, 22f, 78f);
        float clampedSat = Math.Clamp(aS, 25f, 98f);
        var accentSk = (MathF.Abs(clampedLit - aL) < 6f && MathF.Abs(clampedSat - aS) < 6f)
            ? rawAccent
            : SKColor.FromHsl(aH, clampedSat, clampedLit);

        var accentHoverSk = SKColor.FromHsl(aH, Math.Min(100f, clampedSat + 6f), clampedLit < 55f ? clampedLit + 8f : clampedLit - 8f);
        var guideGlowSk = SKColor.FromHsl(aH, Math.Clamp(clampedSat * 0.75f, 35f, 85f), theme.IsDarkTheme ? 65f : 82f);

        theme.AccentColor = Hex(rawAccent);
        theme.AccentHoverColor = Hex(accentHoverSk);
        theme.ButtonSecondaryHoverBorderColor = Hex(accentSk);
        theme.HeaderActionHoverBorderColor = Hex(accentSk);
        theme.HeaderModeActiveColor = Hex(accentSk);
        theme.HeaderModeActiveHoverColor = Hex(accentHoverSk);
        theme.HeaderModeInactiveHoverBorderColor = Hex(accentSk);
        theme.GuideGlowColor = Hex(guideGlowSk);
    }

    public static void CycleHeaderColor(CustomTheme theme)
    {
        if (theme.ExtractedPalette.Count == 0) return;
        var current = SKColor.TryParse(theme.HeaderBgColor, out var curSk) ? curSk : new SKColor(40, 35, 38);
        current.ToHsl(out float curH, out _, out float curL);

        // Sceglie il prossimo colore della palette e genera una testata espressiva (scura, media/vivace o chiara)
        int nextIdx = FindNextPaletteIndex(theme.ExtractedPalette, curH);
        var baseColor = SKColor.Parse(theme.ExtractedPalette[nextIdx]);
        baseColor.ToHsl(out float h, out float s, out float l);

        // Alterna anche il registro luminoso della testata (profonda -> cromatica vivace -> chiara/galleria)
        float targetLit = curL < 28f
            ? Math.Clamp(l, 32f, 52f)
            : (curL < 58f ? Math.Clamp(l, 76f, 90f) : Math.Clamp(l, 15f, 27f));
        float targetSat = Math.Clamp(s * 0.92f, 22f, 86f);

        var headerBgSk = SKColor.FromHsl(h, targetSat, targetLit);
        ApplyHeaderTokensOnly(theme, headerBgSk);
    }

    public static void CycleCardColor(CustomTheme theme)
    {
        if (theme.ExtractedPalette.Count == 0) return;
        var current = SKColor.TryParse(theme.CardColor, out var curSk) ? curSk : new SKColor(245, 240, 235);
        current.ToHsl(out float curH, out _, out float curL);

        int nextIdx = FindNextPaletteIndex(theme.ExtractedPalette, curH);
        var baseColor = SKColor.Parse(theme.ExtractedPalette[nextIdx]);
        baseColor.ToHsl(out float h, out float s, out float l);

        float targetLit;
        float targetSat;
        if (theme.IsDarkTheme)
        {
            targetLit = curL < 26f ? Math.Clamp(l, 27f, 40f) : Math.Clamp(l, 16f, 25f);
            targetSat = Math.Clamp(s * 0.75f, 16f, 56f);
        }
        else
        {
            targetLit = curL > 91f ? Math.Clamp(l, 80f, 89f) : Math.Clamp(l, 90f, 96f);
            targetSat = Math.Clamp(s * 0.70f, 12f, 48f);
        }

        var cardSk = SKColor.FromHsl(h, targetSat, targetLit);
        var paperSk = SKColor.TryParse(theme.PaperColor, out var pSk) ? pSk : cardSk;
        var inkSk = SKColor.TryParse(theme.InkColor, out var iSk) ? iSk : new SKColor(30, 25, 28);
        var accentSk = SKColor.TryParse(theme.AccentColor, out var aSk) ? aSk : new SKColor(140, 62, 82);

        ApplySurfaceAndInkTokens(theme, cardSk, paperSk, inkSk, accentSk);
    }

    public static void CyclePaperColor(CustomTheme theme)
    {
        if (theme.ExtractedPalette.Count == 0) return;
        var current = SKColor.TryParse(theme.PaperColor, out var curSk) ? curSk : new SKColor(240, 235, 228);
        current.ToHsl(out float curH, out _, out float curL);

        int nextIdx = FindNextPaletteIndex(theme.ExtractedPalette, curH);
        var baseColor = SKColor.Parse(theme.ExtractedPalette[nextIdx]);
        baseColor.ToHsl(out float h, out float s, out float l);

        float targetLit = theme.IsDarkTheme
            ? (curL < 16f ? Math.Clamp(l, 18f, 28f) : Math.Clamp(l, 10f, 16f))
            : (curL > 88f ? Math.Clamp(l, 75f, 85f) : Math.Clamp(l, 87f, 95f));
        float targetSat = Math.Clamp(s * 0.75f, 12f, 52f);

        var paperSk = SKColor.FromHsl(h, targetSat, targetLit);
        var cardSk = SKColor.TryParse(theme.CardColor, out var cSk) ? cSk : paperSk;
        var inkSk = SKColor.TryParse(theme.InkColor, out var iSk) ? iSk : new SKColor(30, 25, 28);
        var accentSk = SKColor.TryParse(theme.AccentColor, out var aSk) ? aSk : new SKColor(140, 62, 82);

        ApplySurfaceAndInkTokens(theme, cardSk, paperSk, inkSk, accentSk);
    }

    public static void CycleInkColor(CustomTheme theme)
    {
        if (theme.ExtractedPalette.Count == 0) return;
        var current = SKColor.TryParse(theme.InkColor, out var curSk) ? curSk : new SKColor(30, 25, 28);
        current.ToHsl(out float curH, out _, out _);

        int nextIdx = FindNextPaletteIndex(theme.ExtractedPalette, curH);
        var baseColor = SKColor.Parse(theme.ExtractedPalette[nextIdx]);
        baseColor.ToHsl(out float h, out float s, out _);

        var cardSk = SKColor.TryParse(theme.CardColor, out var cSk) ? cSk : new SKColor(245, 240, 235);
        cardSk.ToHsl(out _, out _, out float cardL);

        bool needLightText = cardL < 54f;
        float inkLit = needLightText ? 92f : 17f;
        float inkSat = needLightText ? Math.Clamp(s * 0.45f, 8f, 35f) : Math.Clamp(s * 0.85f, 18f, 62f);

        var inkSk = SKColor.FromHsl(h, inkSat, inkLit);
        var paperSk = SKColor.TryParse(theme.PaperColor, out var pSk) ? pSk : cardSk;
        var accentSk = SKColor.TryParse(theme.AccentColor, out var aSk) ? aSk : new SKColor(140, 62, 82);

        ApplySurfaceAndInkTokens(theme, cardSk, paperSk, inkSk, accentSk);
    }

    private static int FindNextPaletteIndex(List<string> palette, float currentHue)
    {
        int bestCurrent = 0;
        float minDiff = float.MaxValue;
        for (int i = 0; i < palette.Count; i++)
        {
            if (SKColor.TryParse(palette[i], out var c))
            {
                c.ToHsl(out float h, out _, out _);
                float diff = MathF.Abs(h - currentHue);
                if (diff > 180f) diff = 360f - diff;
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestCurrent = i;
                }
            }
        }
        return (bestCurrent + 1) % palette.Count;
    }

    private static void SynthesizeFreeThemeTokens(
        CustomTheme theme,
        SKColor accentCentroid,
        SKColor headerCentroid,
        SKColor cardCentroid,
        SKColor paperCentroid,
        SKColor inkCentroid,
        bool isDark,
        string atmosphereName,
        Random rnd)
    {
        accentCentroid.ToHsl(out float aH, out float aS, out float aL);
        headerCentroid.ToHsl(out float hH, out float hS, out float hL);
        cardCentroid.ToHsl(out float cH, out float cS, out float cL);
        paperCentroid.ToHsl(out float pH, out float pS, out float pL);
        inkCentroid.ToHsl(out float iH, out float iS, out _);

        // 1. ACCENTO: fedele al colore estratto dall'opera
        float accentSat = Math.Clamp(aS, 32f, 96f);
        float accentLit = isDark ? Math.Clamp(aL, 46f, 72f) : Math.Clamp(aL, 28f, 62f);
        var accentSk = SKColor.FromHsl(aH, accentSat, accentLit);

        // 2. TESTATA (HEADER): grande libertà cromatica e luminosa
        // Può essere una tinta satura profonda, un tono medio dipinto (es. blu di Prussia, terracotta, verde bosco, ocra)
        // o persino una testata chiara da galleria
        float headerSat = Math.Clamp(Math.Max(hS * 0.90f, aS * 0.55f), 20f, 85f);
        float headerLit;
        double headerStyleRoll = rnd.NextDouble();
        if (isDark)
        {
            // In modalità notturna: da 12% fino a 38% di luminosità, con saturazione viva
            headerLit = Math.Clamp(hL, 13f, 36f);
            if (headerStyleRoll < 0.45) headerLit = (float)(16.0 + rnd.NextDouble() * 20.0);
        }
        else
        {
            if (headerStyleRoll < 0.22)
            {
                // Testata chiara/pastello d'autore (con testo scuro automatico)
                headerLit = (float)(78.0 + rnd.NextDouble() * 12.0);
                headerSat = Math.Clamp(headerSat * 0.75f, 18f, 55f);
            }
            else if (headerStyleRoll < 0.70)
            {
                // Testata pittorica vivace di mezzo tono (26% - 48% L)
                headerLit = (float)(26.0 + rnd.NextDouble() * 22.0);
            }
            else
            {
                // Testata profonda ma ricca di colore (16% - 28% L)
                headerLit = (float)(16.0 + rnd.NextDouble() * 12.0);
            }
        }
        var headerBgSk = SKColor.FromHsl(hH, headerSat, headerLit);

        // 3. SCHEDA (CARD) & SFONDO (PAPER): libertà reale di saturazione e tono
        SKColor cardSk;
        SKColor paperSk;
        SKColor inkSk;

        if (isDark)
        {
            // Sfondo notturno: da 10% a 22% L, con pigmento ricco (fino a 50% sat)
            float paperSat = Math.Clamp(Math.Max(pS * 0.75f, 16f), 14f, 50f);
            float paperLit = (float)(11.0 + rnd.NextDouble() * 10.0);
            paperSk = SKColor.FromHsl(pH, paperSat, paperLit);

            // Scheda notturna: molto più libera! Può avere un colore ben distinto (20% - 35% L, fino a 55% sat)
            float cardHue = (cS > 10f) ? cH : aH;
            float cardSat = Math.Clamp(Math.Max(cS * 0.80f, 20f), 18f, 56f);
            float cardLit = Math.Clamp(paperLit + (float)(7.0 + rnd.NextDouble() * 10.0), 19f, 35f);
            cardSk = SKColor.FromHsl(cardHue, cardSat, cardLit);

            // Testo chiaro: avorio, crema, perla o pastello tenue (86% - 96% L, fino a 35% sat)
            float inkHue = (iS > 8f) ? iH : cardHue;
            float inkSat = Math.Clamp(iS * 0.55f, 8f, 35f);
            float inkLit = (float)(88.0 + rnd.NextDouble() * 7.5);
            inkSk = SKColor.FromHsl(inkHue, inkSat, inkLit);
        }
        else
        {
            bool isParchment = atmosphereName == "Carta d'Autore";
            float cardHue = (cS > 8f) ? cH : aH;
            float paperHue = (pS > 8f) ? pH : cardHue;

            // Saturazione libera per le schede: da 12% fino a 46% (niente più bianco piatto obbligatorio!)
            float cardSat = isParchment
                ? Math.Clamp(Math.Max(cS * 0.75f, 20f), 16f, 48f)
                : Math.Clamp(Math.Max(cS * 0.65f, 14f), 12f, 42f);

            float paperSat = isParchment
                ? Math.Clamp(Math.Max(pS * 0.80f, 22f), 18f, 50f)
                : Math.Clamp(Math.Max(pS * 0.70f, 15f), 12f, 44f);

            // Alterna tra: Scheda più luminosa dello Sfondo oppure Scheda colorata su Sfondo chiaro
            if (rnd.NextDouble() < 0.60)
            {
                float pLit = isParchment
                    ? (float)(77.0 + rnd.NextDouble() * 10.0)
                    : (float)(82.0 + rnd.NextDouble() * 9.0);
                float cLit = Math.Clamp(pLit + (float)(6.0 + rnd.NextDouble() * 6.0), 86f, 96.5f);
                paperSk = SKColor.FromHsl(paperHue, paperSat, pLit);
                cardSk = SKColor.FromHsl(cardHue, cardSat, cLit);
            }
            else
            {
                // Scheda materica/colorata (80% - 89% L) su sfondo chiaro coordinato (91% - 96% L)
                float cLit = isParchment
                    ? (float)(80.0 + rnd.NextDouble() * 8.0)
                    : (float)(83.0 + rnd.NextDouble() * 7.0);
                float pLit = Math.Clamp(cLit + (float)(6.0 + rnd.NextDouble() * 5.0), 90f, 96.5f);
                cardSk = SKColor.FromHsl(cardHue, cardSat, cLit);
                paperSk = SKColor.FromHsl(paperHue, paperSat * 0.75f, pLit);
            }

            // Testo scuro: inchiostro pigmentato (blu notte, seppia, verde cipresso, prugna, terra d'ombra)
            float inkHue = (iS > 10f) ? iH : hH;
            float inkSat = Math.Clamp(Math.Max(iS * 0.85f, 22f), 18f, 62f);
            float inkLit = (float)(12.0 + rnd.NextDouble() * 11.0);
            inkSk = SKColor.FromHsl(inkHue, inkSat, inkLit);
        }

        // Applica tutti i token in modo armonico
        ApplyHeaderTokensOnly(theme, headerBgSk);
        ApplySurfaceAndInkTokens(theme, cardSk, paperSk, inkSk, accentSk);
        RecalibrateThemeWithAccent(theme, Hex(accentSk));
    }

    private static void ApplyHeaderTokensOnly(CustomTheme theme, SKColor headerBgSk)
    {
        headerBgSk.ToHsl(out float hH, out float hS, out float hL);
        bool isDarkHeader = hL < 56f;

        var headerBorderSk = SKColor.FromHsl(hH, Math.Min(100f, hS * 1.05f), isDarkHeader ? Math.Max(5f, hL - 6f) : Math.Max(40f, hL - 11f));
        var headerTextSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.25f, 4f, 20f), isDarkHeader ? 95.5f : 13.5f);
        var headerSubtextSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.45f, 10f, 35f), isDarkHeader ? 80.0f : 32.0f);

        float actionLit = isDarkHeader ? (hL < 40f ? hL + 8.5f : hL - 8.5f) : hL - 7.5f;
        var headerActionSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.90f, 14f, 70f), Math.Clamp(actionLit, 12f, 88f));
        var headerActionBorderSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.85f, 14f, 65f), Math.Clamp(isDarkHeader ? actionLit + 9f : actionLit - 9f, 18f, 82f));
        var headerActionHoverSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.95f, 16f, 75f), Math.Clamp(isDarkHeader ? actionLit + 5f : actionLit - 5f, 15f, 85f));
        var headerInactiveSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.95f, 14f, 68f), Math.Clamp(isDarkHeader ? hL - 4f : hL - 5f, 8f, 86f));
        var headerDividerSk = SKColor.FromHsl(hH, Math.Clamp(hS * 0.80f, 14f, 60f), Math.Clamp(isDarkHeader ? hL + 10f : hL - 10f, 16f, 82f));

        theme.HeaderBgColor = Hex(headerBgSk);
        theme.HeaderBorderColor = Hex(headerBorderSk);
        theme.HeaderTextColor = Hex(headerTextSk);
        theme.HeaderSubtextColor = Hex(headerSubtextSk);
        theme.HeaderActionColor = Hex(headerActionSk);
        theme.HeaderActionBorderColor = Hex(headerActionBorderSk);
        theme.HeaderActionHoverColor = Hex(headerActionHoverSk);
        theme.HeaderModeInactiveColor = Hex(headerInactiveSk);
        theme.HeaderModeInactiveTextColor = Hex(headerSubtextSk);
        theme.HeaderModeInactiveBorderColor = Hex(headerActionSk);
        theme.HeaderModeInactiveHoverColor = Hex(headerActionSk);
        theme.HeaderDividerColor = Hex(headerDividerSk);
    }

    private static void ApplySurfaceAndInkTokens(CustomTheme theme, SKColor cardSk, SKColor paperSk, SKColor inkSk, SKColor accentSk)
    {
        cardSk.ToHsl(out float cH, out float cS, out float cL);
        paperSk.ToHsl(out _, out _, out _);
        inkSk.ToHsl(out float iH, out float iS, out float iL);
        accentSk.ToHsl(out float aH, out float aS, out _);

        bool isDarkSurface = cL < 54f;
        theme.IsDarkTheme = isDarkSurface;

        // Garantisce contrasto di lettura tra Testo e Scheda senza appiattire la tinta
        if (isDarkSurface && iL < 76f)
            inkSk = SKColor.FromHsl(iH, Math.Clamp(iS, 8f, 35f), 90f);
        else if (!isDarkSurface && iL > 34f)
            inkSk = SKColor.FromHsl(iH, Math.Clamp(iS, 16f, 60f), 18f);

        inkSk.ToHsl(out iH, out iS, out iL);
        var inkHoverSk = SKColor.FromHsl(iH, iS, isDarkSurface ? Math.Min(99f, iL + 5f) : Math.Max(5f, iL - 6f));
        var textMutedSk = SKColor.FromHsl(iH, Math.Clamp(iS * 0.75f, 10f, 40f), isDarkSurface ? Math.Clamp(cL + 42f, 62f, 78f) : Math.Clamp(cL - 46f, 30f, 48f));

        var borderSubtleSk = SKColor.FromHsl(cH, Math.Clamp(cS * 1.05f, 10f, 48f), isDarkSurface ? Math.Clamp(cL + 10f, 24f, 48f) : Math.Clamp(cL - 10f, 68f, 88f));
        var controlHoverSk = SKColor.FromHsl(cH, Math.Clamp(cS * 0.95f, 10f, 45f), isDarkSurface ? Math.Clamp(cL + 6f, 22f, 44f) : Math.Clamp(cL - 5f, 74f, 94f));
        var btnSecBorderSk = SKColor.FromHsl(cH, Math.Clamp(cS * 1.1f, 14f, 50f), isDarkSurface ? Math.Clamp(cL + 15f, 28f, 52f) : Math.Clamp(cL - 15f, 62f, 84f));
        var sageSk = SKColor.FromHsl(aH, Math.Clamp(aS * 0.45f, 16f, 46f), isDarkSurface ? Math.Clamp(cL + 8f, 22f, 40f) : Math.Clamp(cL - 6f, 76f, 91f));

        theme.PaperColor = Hex(paperSk);
        theme.CardColor = Hex(cardSk);
        theme.InkColor = Hex(inkSk);
        theme.InkHoverColor = Hex(inkHoverSk);
        theme.TextMutedColor = Hex(textMutedSk);
        theme.BorderSubtleColor = Hex(borderSubtleSk);
        theme.ControlHoverColor = Hex(controlHoverSk);
        theme.SecondaryHoverColor = Hex(controlHoverSk);
        theme.ButtonSecondaryBorderColor = Hex(btnSecBorderSk);
        theme.SageColor = Hex(sageSk);
    }

    private static double DistSq(SKColor a, SKColor b)
    {
        double dr = a.Red - b.Red;
        double dg = a.Green - b.Green;
        double db = a.Blue - b.Blue;
        return dr * dr + dg * dg + db * db;
    }

    private static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
}
