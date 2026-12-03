using ContentFactory.Core.Visuals;

namespace ContentFactory.Core.Images;

/// <summary>Prompt positivo e negativo effettivamente inviati al generatore di immagini.</summary>
/// <param name="SceneText">
/// Parte del prompt positivo che descrive la scena (inquadratura, soggetti, gruppi, relazioni, oggetti, ambiente,
/// colori, illuminazione), senza stile e tecnica: è la "descrizione inglese effettivamente usata", registrata nei metadati.
/// </param>
/// <param name="EstimatedSceneTokens">Stima dei token della parte di scena (vedi <see cref="PromptTokenEstimator"/>).</param>
/// <param name="EstimatedTokens">Stima dei token dell'intero prompt positivo.</param>
public sealed record ImagePrompt(
    string Positive, string Negative, string? SceneText = null, int EstimatedSceneTokens = 0, int EstimatedTokens = 0);

/// <summary>
/// Elemento della scena già risolto (soggetto del catalogo, gruppo o oggetto): categoria, tratti ordinati per
/// importanza, posizione e azione propria. <paramref name="Count"/> vale solo per i gruppi.
/// </summary>
public sealed record PromptEntity(
    string Id, string Ref, IReadOnlyList<string> Traits, string Position = "", string Action = "", string Count = "");

/// <summary>
/// Contenuto strutturato di una scena (traduzione v4) già risolto. Le interazioni sono già rese con i <c>ref</c>
/// al posto dei segnaposto. Stringhe e liste vuote = non specificato.
/// </summary>
public sealed record ImageSceneContent(
    string Framing,
    IReadOnlyList<PromptEntity> Subjects,
    IReadOnlyList<PromptEntity> Groups,
    IReadOnlyList<PromptEntity> Objects,
    IReadOnlyList<string> Interactions,
    string Environment,
    string Palette,
    string Lighting,
    IReadOnlyList<string> Avoid);

/// <summary>
/// Compone i prompt di un'immagine di scena in modo deterministico. Funzione pura e generica: il contenuto arriva dalla
/// traduzione strutturata della scena, stile e tecnica dallo snapshot del profilo visivo, il resto dalla configurazione.
/// Nessuna regola specifica per nicchie, pubblici o stili; nessuna parola aggiunta dal builder.
/// </summary>
/// <remarks>
/// Ordine del prompt positivo: inquadratura; soggetti e gruppi (ciascuno in un'unità con categoria, tratti, posizione e
/// azione, così aspetto e azione restano legati); relazioni, ciascuna una sola volta; oggetti; ambiente; schema di colori
/// della scena (altrimenti la Palette del profilo); illuminazione della scena (altrimenti quella del profilo); Style;
/// Technique; suffisso. Con molti soggetti o quando la scena supera il budget indicativo di token si usano le forme
/// brevi (categoria + primi tratti, già ordinati per importanza); nessun contenuto viene mai scartato per rispettare il
/// budget: l'eventuale superamento è solo registrato nella stima dei token. Le esclusioni vanno nel negative prompt.
/// </remarks>
public static class ImagePromptBuilder
{
    /// <summary>Da questo numero di soggetti e gruppi in una scena si usano le forme brevi.</summary>
    public const int CrowdedSceneThreshold = 3;

    /// <summary>Budget indicativo (token stimati) della parte di scena del prompt positivo.</summary>
    public const int SceneTokenBudget = 75;

    private const string Separator = ", ";

    // Un punto tra un'unità e l'altra tiene separati aspetto e azione di ciascuna.
    private const string UnitSeparator = ". ";

    private static readonly char[] TrailingPunctuation = { ' ', '.', ',', ';', ':' };

    /// <param name="scene">Contenuto strutturato della scena.</param>
    /// <param name="visual">Snapshot del profilo visivo dello script; null = nessun profilo.</param>
    /// <param name="styleSuffix">Suffisso di stile facoltativo dalla configurazione, aggiunto per ultimo.</param>
    /// <param name="defaultNegativePrompt">
    /// Negative prompt usato solo se il profilo non ne ha uno proprio (il negative del profilo ha la priorità).
    /// </param>
    public static ImagePrompt Build(
        ImageSceneContent scene, VisualSnapshot? visual, string? styleSuffix, string? defaultNegativePrompt)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var subjects = Valid(scene.Subjects);
        var groups = Valid(scene.Groups);
        var objects = Valid(scene.Objects);
        var interactions = (scene.Interactions ?? Array.Empty<string>())
            .Select(Clean).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var framing = Clean(scene.Framing);
        var environment = Clean(scene.Environment);

        if (subjects.Count + groups.Count + objects.Count == 0 && environment.Length == 0 && framing.Length == 0)
        {
            throw new ArgumentException(
                "La scena non ha né soggetti, gruppi, oggetti, ambiente né inquadratura.", nameof(scene));
        }

        // Colori e luce della scena vincono sempre; il profilo fornisce solo i valori predefiniti.
        var palette = FirstNonBlank(scene.Palette, visual?.Palette);
        var lighting = FirstNonBlank(scene.Lighting, visual?.Lighting);

        var crowded = subjects.Count + groups.Count >= CrowdedSceneThreshold;
        var sceneSegments = Compose(framing, subjects, groups, interactions, objects, environment, palette, lighting, crowded);

        // Troppo lunga con le forme complete: si passa a quelle brevi, ma solo se così si accorcia davvero.
        if (!crowded && subjects.Count + groups.Count > 0
            && PromptTokenEstimator.Estimate(string.Join(Separator, sceneSegments)) > SceneTokenBudget)
        {
            var shortened = Compose(framing, subjects, groups, interactions, objects, environment, palette, lighting, true);
            if (PromptTokenEstimator.Estimate(string.Join(Separator, shortened))
                < PromptTokenEstimator.Estimate(string.Join(Separator, sceneSegments)))
            {
                sceneSegments = shortened;
            }
        }

        var sceneText = string.Join(Separator, sceneSegments);
        var styleSegments = new[] { visual?.Style, visual?.Technique, styleSuffix }.Select(Clean);
        var positive = string.Join(Separator, Distinct(sceneSegments.Concat(styleSegments)));

        var profileNegative = Clean(visual?.NegativePrompt);
        var negative = BuildNegative(
            profileNegative.Length > 0 ? profileNegative : Clean(defaultNegativePrompt), scene.Avoid);

        return new ImagePrompt(
            positive, negative, sceneText,
            PromptTokenEstimator.Estimate(sceneText), PromptTokenEstimator.Estimate(positive));
    }

    // Elementi con categoria, senza ripetizioni dello stesso id.
    private static List<PromptEntity> Valid(IReadOnlyList<PromptEntity>? entities)
        => (entities ?? Array.Empty<PromptEntity>())
            .Where(e => e is not null && Clean(e.Ref).Length > 0)
            .DistinctBy(e => e.Id?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Segmenti della parte di scena, senza vuoti né ripetizioni.
    private static List<string> Compose(
        string framing, IReadOnlyList<PromptEntity> subjects, IReadOnlyList<PromptEntity> groups,
        IReadOnlyList<string> interactions, IReadOnlyList<PromptEntity> objects, string environment,
        string palette, string lighting, bool useShort)
    {
        var characters = subjects.Select(s => Unit(s, useShort))
            .Concat(groups.Select(g => Unit(g, useShort)))
            .Where(u => u.Length > 0);

        // Gli oggetti restano sempre completi: sono pochi e le loro caratteristiche non vanno perse.
        var things = objects.Select(o => Unit(o, useShort: false)).Where(u => u.Length > 0);

        var segments = new List<string> { framing, string.Join(UnitSeparator, characters) };
        segments.AddRange(interactions);
        segments.Add(string.Join(UnitSeparator, things));
        segments.Add(environment);
        segments.Add(palette);
        segments.Add(lighting);

        return Distinct(segments);
    }

    // Categoria (con la quantità, per i gruppi), tratti, posizione e azione nella stessa unità.
    private static string Unit(PromptEntity entity, bool useShort)
    {
        var count = Clean(entity.Count);
        var head = count.Length > 0 ? $"{count} {Clean(entity.Ref)}" : Clean(entity.Ref);

        var parts = new List<string> { head };
        parts.AddRange(SubjectForms.TraitsFor(entity.Traits, useShort).Select(Clean));
        parts.Add(Clean(entity.Position));
        parts.Add(Clean(entity.Action));

        return string.Join(Separator, parts.Where(p => p.Length > 0));
    }

    // Negative del profilo (o predefinito) più le esclusioni della scena non già contenute, al massimo 3.
    private static string BuildNegative(string baseNegative, IReadOnlyList<string>? avoid)
    {
        var parts = new List<string>();
        if (baseNegative.Length > 0)
        {
            parts.Add(baseNegative);
        }

        // Si confrontano i termini interi (separati da virgola), non le sottostringhe: "car" non è in "scary".
        var existing = baseNegative
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var term in (avoid ?? Array.Empty<string>())
                     .Select(Clean)
                     .Where(t => t.Length > 0)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Take(SceneDescriptionTranslationPrompt.MaxAvoidTerms))
        {
            if (!existing.Contains(term))
            {
                parts.Add(term);
            }
        }

        return string.Join(Separator, parts);
    }

    private static string FirstNonBlank(string? preferred, string? fallback)
    {
        var first = Clean(preferred);
        return first.Length > 0 ? first : Clean(fallback);
    }

    // Segmenti vuoti scartati e ripetizioni identiche (senza distinzione di maiuscole) eliminate.
    private static List<string> Distinct(IEnumerable<string> segments)
        => segments
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Spazi e punteggiatura finale vengono tolti: i segmenti sono separati da virgole, senza ", ." o doppie virgole.
    private static string Clean(string? value)
        => (value ?? string.Empty).Trim().TrimEnd(TrailingPunctuation);
}
