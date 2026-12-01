using ContentFactory.Core.Visuals;

namespace ContentFactory.Core.Images;

/// <summary>Prompt positivo e negativo effettivamente inviati al generatore di immagini.</summary>
/// <param name="SceneText">
/// Parte del prompt positivo che descrive la scena (personaggi, azioni e ambiente, colori, illuminazione),
/// senza stile e tecnica: è la "descrizione inglese effettivamente usata", registrata nei metadati.
/// </param>
public sealed record ImagePrompt(string Positive, string Negative, string? SceneText = null);

/// <summary>
/// Contenuto strutturato di una scena (traduzione v2) già risolto: i personaggi presenti con la loro descrizione
/// canonica, azioni e ambiente, colori e illuminazione richiesti dalla scena (stringhe vuote se non specificati).
/// </summary>
public sealed record ImageSceneContent(
    IReadOnlyList<CharacterDescription> Characters, string Description, string Colors, string Lighting);

/// <summary>
/// Compone i prompt di un'immagine di scena in modo deterministico. Funzione pura e generica: il contenuto arriva dalla
/// traduzione strutturata della scena, stile e tecnica dallo snapshot del profilo visivo, il resto dalla configurazione.
/// Nessuna regola specifica per nicchie, pubblici o stili; nessuna parola aggiunta dal builder.
/// </summary>
/// <remarks>
/// Ordine del prompt positivo: personaggi della scena; azioni e ambiente; colori; illuminazione; Style; Technique;
/// suffisso. Il contenuto della scena viene per primo perché ComfyUI divide il prompt in blocchi da 77 token e i primi
/// pesano di più. Colori e illuminazione della scena hanno priorità assoluta: Palette e Lighting del profilo sono solo
/// valori predefiniti, usati al posto dei campi della scena quando questi sono vuoti.
/// </remarks>
public static class ImagePromptBuilder
{
    /// <summary>Da questo numero di personaggi in una scena si usano descrizioni concise.</summary>
    public const int CrowdedSceneThreshold = 3;

    /// <summary>Descrizione concisa: si tengono i primi tag (specie e tratti più distintivi, come ordinati nel catalogo).</summary>
    public const int CrowdedMaxTags = 3;

    /// <summary>Descrizione concisa senza virgole: si tengono le prime parole.</summary>
    public const int CrowdedMaxWordsWithoutTags = 12;

    private const string Separator = ", ";

    // Un punto tra un personaggio e l'altro tiene separate le caratteristiche fisiche di ciascuno.
    private const string CharacterSeparator = ". ";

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

        var characters = CharacterBlock(scene.Characters);
        var description = Clean(scene.Description);

        if (characters.Length == 0 && description.Length == 0)
        {
            throw new ArgumentException("La scena non ha né personaggi né descrizione.", nameof(scene));
        }

        // Colori e luce della scena vincono sempre; il profilo fornisce solo i valori predefiniti.
        var colors = FirstNonBlank(scene.Colors, visual?.Palette);
        var lighting = FirstNonBlank(scene.Lighting, visual?.Lighting);

        var sceneSegments = Distinct(new[] { characters, description, colors, lighting });
        var styleSegments = new[] { visual?.Style, visual?.Technique, styleSuffix }.Select(Clean);

        var sceneText = string.Join(Separator, sceneSegments);
        var positive = string.Join(Separator, Distinct(sceneSegments.Concat(styleSegments)));

        var profileNegative = Clean(visual?.NegativePrompt);
        var negative = profileNegative.Length > 0 ? profileNegative : Clean(defaultNegativePrompt);

        return new ImagePrompt(positive, negative, sceneText);
    }

    // Descrizioni canoniche dei personaggi presenti, verbatim e separate; concise da tre personaggi in su.
    private static string CharacterBlock(IReadOnlyList<CharacterDescription> characters)
    {
        var distinct = (characters ?? Array.Empty<CharacterDescription>())
            .Where(c => c is not null && Clean(c.Description).Length > 0)
            .DistinctBy(c => c.Name?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(c => Clean(c.Description))
            .ToList();

        if (distinct.Count >= CrowdedSceneThreshold)
        {
            distinct = distinct.Select(Compact).ToList();
        }

        return string.Join(CharacterSeparator, distinct);
    }

    // Prefisso della descrizione canonica (mai riscritta): specie e primi tratti distintivi.
    private static string Compact(string description)
    {
        var tags = description.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (tags.Length > CrowdedMaxTags)
        {
            return string.Join(Separator, tags.Take(CrowdedMaxTags));
        }

        if (tags.Length <= 1)
        {
            var words = description.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > CrowdedMaxWordsWithoutTags)
            {
                return string.Join(' ', words.Take(CrowdedMaxWordsWithoutTags));
            }
        }

        return description;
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
