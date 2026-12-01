using System.Globalization;

namespace ContentFactory.Core.Images;

/// <summary>Traduzione strutturata di una scena salvata nel file, con l'impronta della descrizione originale da cui deriva.</summary>
/// <param name="Characters">Nomi dei personaggi presenti, tra quelli del catalogo del file.</param>
/// <param name="Description">Azioni e ambiente (senza le caratteristiche fisiche dei personaggi).</param>
/// <param name="Colors">Colori richiesti esplicitamente dalla scena (vuoto se nessuno).</param>
/// <param name="Lighting">Illuminazione richiesta esplicitamente dalla scena (vuoto se nessuna).</param>
public sealed record SceneTranslationEntry(
    int Order,
    string SourceHash,
    IReadOnlyList<string> Characters,
    string Description,
    string Colors,
    string Lighting);

/// <summary>
/// Traduzioni strutturate (schema v2) delle descrizioni visive di uno script (<c>visual-descriptions.en.json</c>,
/// nella cartella delle immagini dello script). Le descrizioni originali restano nello script, nella lingua
/// originale; il file è solo una cache riutilizzabile finché le descrizioni originali non cambiano.
/// </summary>
/// <param name="Version">Versione del formato del file.</param>
/// <param name="PromptVersion">Versione delle istruzioni di traduzione usate (<see cref="SceneDescriptionTranslationPrompt.Version"/>).</param>
/// <param name="ScriptId">Script a cui appartengono le traduzioni.</param>
/// <param name="SourceFingerprint">Impronta di tutte le descrizioni originali (e del loro ordine) usate per la traduzione.</param>
/// <param name="Characters">Catalogo canonico: descrizione fisica breve di ogni personaggio.</param>
/// <param name="Scenes">Una voce strutturata per scena.</param>
public sealed record SceneTranslationFile(
    int Version,
    int PromptVersion,
    int ScriptId,
    string SourceFingerprint,
    DateTime GeneratedAtUtc,
    IReadOnlyList<CharacterDescription> Characters,
    IReadOnlyList<SceneTranslationEntry> Scenes)
{
    /// <summary>2 = schema strutturato (personaggi per scena, colori, illuminazione). Il formato 1 non è più valido.</summary>
    public const int CurrentVersion = 2;

    /// <summary>Voce della scena, oppure null se il file non la contiene.</summary>
    public SceneTranslationEntry? SceneFor(int order)
        => Scenes.FirstOrDefault(s => s.Order == order);

    /// <summary>Descrizione canonica di un personaggio del catalogo (senza distinzione tra maiuscole e minuscole).</summary>
    public string? CharacterDescriptionFor(string name)
        => Characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Description;

    /// <summary>
    /// Contenuto strutturato di una scena per il prompt: <b>solo</b> i personaggi indicati dalla scena, con la loro
    /// descrizione canonica (nell'ordine della scena), azioni e ambiente, colori e illuminazione. Null se la scena
    /// non è nel file. La composizione del prompt è compito di <see cref="ImagePromptBuilder"/>.
    /// </summary>
    public ImageSceneContent? ImageContentFor(int order)
    {
        var scene = SceneFor(order);
        if (scene is null)
        {
            return null;
        }

        var characters = new List<CharacterDescription>();
        foreach (var name in scene.Characters ?? Array.Empty<string>())
        {
            var match = Characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                characters.Add(match);
            }
        }

        return new ImageSceneContent(characters, scene.Description, scene.Colors, scene.Lighting);
    }
}

/// <summary>Impronte delle descrizioni originali e regola di riuso delle traduzioni salvate. Funzioni pure.</summary>
public static class SceneTranslationFingerprint
{
    /// <summary>Impronta di una singola descrizione originale (spazi esterni e tipo di a capo non contano).</summary>
    public static string DescriptionHash(string description)
        => SceneImageFingerprint.Hash("scene-source", SceneImageFingerprint.Normalize(description));

    /// <summary>Impronta di tutte le descrizioni originali, in ordine: cambia se ne cambia una, o se cambia il numero delle scene.</summary>
    public static string Compute(IReadOnlyList<SceneDescriptionInput> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        var parts = new List<string> { "translation-source", scenes.Count.ToString(CultureInfo.InvariantCulture) };
        foreach (var scene in scenes)
        {
            parts.Add(scene.Order.ToString(CultureInfo.InvariantCulture));
            parts.Add(DescriptionHash(scene.Description));
        }

        return SceneImageFingerprint.Hash(parts.ToArray());
    }

    /// <summary>
    /// True se il file può essere riutilizzato per queste descrizioni: formato e istruzioni di traduzione attuali,
    /// stesso script, stessa impronta, e per ogni scena una voce coerente (descrizione non vuota, derivata dalla
    /// descrizione originale corrente, con personaggi presenti nel catalogo del file). In ogni altro caso, compresi i
    /// file del formato precedente, la traduzione va rifatta.
    /// </summary>
    public static bool IsReusable(SceneTranslationFile? file, int scriptId, IReadOnlyList<SceneDescriptionInput> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        if (file is null
            || file.Version != SceneTranslationFile.CurrentVersion
            || file.PromptVersion != SceneDescriptionTranslationPrompt.Version
            || file.ScriptId != scriptId
            || file.Characters is null
            || file.Scenes is null
            || file.Scenes.Count != scenes.Count
            || file.SourceFingerprint != Compute(scenes))
        {
            return false;
        }

        foreach (var scene in scenes)
        {
            var entry = file.Scenes.FirstOrDefault(s => s.Order == scene.Order);

            if (entry is null
                || entry.Characters is null
                || string.IsNullOrWhiteSpace(entry.Description)
                || entry.SourceHash != DescriptionHash(scene.Description)
                || entry.Characters.Any(name => file.CharacterDescriptionFor(name) is null))
            {
                return false;
            }
        }

        return true;
    }
}
