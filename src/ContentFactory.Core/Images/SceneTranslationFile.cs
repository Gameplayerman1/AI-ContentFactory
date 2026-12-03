using System.Globalization;
using System.Text.RegularExpressions;

namespace ContentFactory.Core.Images;

/// <summary>Traduzione strutturata di una scena salvata nel file, con l'impronta della descrizione originale da cui deriva.</summary>
public sealed record SceneTranslationEntry(
    int Order,
    string SourceHash,
    string Framing,
    IReadOnlyList<SceneSubjectEntry> Subjects,
    IReadOnlyList<SceneGroup> Groups,
    IReadOnlyList<SceneObject> Objects,
    IReadOnlyList<SceneInteraction> Interactions,
    string Environment,
    string Palette,
    string Lighting,
    IReadOnlyList<string> Avoid);

/// <summary>
/// Traduzioni strutturate (schema v4) delle descrizioni visive di uno script (<c>visual-descriptions.en.json</c>,
/// nella cartella delle immagini dello script). Le descrizioni originali restano nello script, nella lingua
/// originale; il file è solo una cache riutilizzabile finché le descrizioni originali non cambiano.
/// </summary>
/// <param name="Version">Versione del formato del file.</param>
/// <param name="PromptVersion">Versione delle istruzioni di traduzione usate (<see cref="SceneDescriptionTranslationPrompt.Version"/>).</param>
/// <param name="ScriptId">Script a cui appartengono le traduzioni.</param>
/// <param name="SourceFingerprint">Impronta di tutte le descrizioni originali (e del loro ordine) usate per la traduzione.</param>
/// <param name="Subjects">Catalogo dei soggetti ricorrenti (ID, nome, ref, tratti ordinati).</param>
/// <param name="Scenes">Una voce strutturata per scena.</param>
public sealed record SceneTranslationFile(
    int Version,
    int PromptVersion,
    int ScriptId,
    string SourceFingerprint,
    DateTime GeneratedAtUtc,
    IReadOnlyList<SubjectDescription> Subjects,
    IReadOnlyList<SceneTranslationEntry> Scenes)
{
    private static readonly Regex Placeholder = new(@"\{([^{}]*)\}", RegexOptions.Compiled);

    /// <summary>4 = catalogo con ID e tratti, gruppi, oggetti, interazioni, luce ed esclusioni con evidenza. I formati precedenti non sono più validi.</summary>
    public const int CurrentVersion = 4;

    /// <summary>Voce della scena, oppure null se il file non la contiene.</summary>
    public SceneTranslationEntry? SceneFor(int order)
        => Scenes.FirstOrDefault(s => s.Order == order);

    /// <summary>Soggetto del catalogo per ID (senza distinzione tra maiuscole e minuscole), oppure null.</summary>
    public SubjectDescription? SubjectFor(string id)
        => Subjects.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Contenuto strutturato di una scena per il prompt: solo i soggetti presenti (con tratti del catalogo, posizione e
    /// azione), i gruppi, gli oggetti, le interazioni già rese con i <c>ref</c> al posto dei segnaposto, ambiente,
    /// schema di colori, luce ed esclusioni. Null se la scena non è nel file. La composizione è compito di
    /// <see cref="ImagePromptBuilder"/>.
    /// </summary>
    public ImageSceneContent? ImageContentFor(int order)
    {
        var scene = SceneFor(order);
        if (scene is null)
        {
            return null;
        }

        var refs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var subjects = new List<PromptEntity>();
        foreach (var item in scene.Subjects ?? Array.Empty<SceneSubjectEntry>())
        {
            var match = SubjectFor(item.Id);
            if (match is not null)
            {
                subjects.Add(new PromptEntity(match.Id, match.Ref, match.Traits, item.Position, item.Action));
                refs[match.Id] = match.Ref;
            }
        }

        var groups = new List<PromptEntity>();
        foreach (var item in scene.Groups ?? Array.Empty<SceneGroup>())
        {
            groups.Add(new PromptEntity(item.Id, item.Ref, item.Traits, item.Position, item.Action, item.Count));
            refs[item.Id] = item.Ref;
        }

        var objects = new List<PromptEntity>();
        foreach (var item in scene.Objects ?? Array.Empty<SceneObject>())
        {
            objects.Add(new PromptEntity(item.Id, item.Ref, item.Traits, item.Position, string.Empty));
            refs[item.Id] = item.Ref;
        }

        var interactions = new List<string>();
        foreach (var item in scene.Interactions ?? Array.Empty<SceneInteraction>())
        {
            var rendered = RenderInteraction(item.Text, refs);
            if (rendered is not null)
            {
                interactions.Add(rendered);
            }
        }

        return new ImageSceneContent(
            scene.Framing, subjects, groups, objects, interactions, scene.Environment, scene.Palette,
            scene.Lighting, scene.Avoid ?? Array.Empty<string>());
    }

    // Sostituisce i segnaposto {id} con il ref dell'elemento; null se qualche segnaposto non è risolvibile.
    internal static string? RenderInteraction(string? text, IReadOnlyDictionary<string, string> refs)
    {
        var unresolved = false;
        var rendered = Placeholder.Replace(text ?? string.Empty, m =>
        {
            if (refs.TryGetValue(m.Groups[1].Value.Trim(), out var reference))
            {
                return reference;
            }

            unresolved = true;
            return m.Value;
        });

        return unresolved || string.IsNullOrWhiteSpace(rendered) ? null : rendered.Trim();
    }

    internal static bool PlaceholdersResolve(string? text, IReadOnlyCollection<string> ids)
        => Placeholder.Matches(text ?? string.Empty)
            .All(m => ids.Contains(m.Groups[1].Value.Trim(), StringComparer.OrdinalIgnoreCase));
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
    /// stesso script, stessa impronta, e per ogni scena una voce coerente (derivata dalla descrizione originale
    /// corrente, con soggetti presenti nel catalogo, interazioni che citano solo elementi della scena, almeno un
    /// elemento o l'ambiente). In ogni altro caso, compresi i file dei formati precedenti, la traduzione va rifatta.
    /// </summary>
    public static bool IsReusable(SceneTranslationFile? file, int scriptId, IReadOnlyList<SceneDescriptionInput> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        if (file is null
            || file.Version != SceneTranslationFile.CurrentVersion
            || file.PromptVersion != SceneDescriptionTranslationPrompt.Version
            || file.ScriptId != scriptId
            || file.Subjects is null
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
                || entry.Subjects is null
                || entry.Groups is null
                || entry.Objects is null
                || entry.Interactions is null
                || entry.SourceHash != DescriptionHash(scene.Description)
                || entry.Subjects.Any(s => s is null || file.SubjectFor(s.Id) is null)
                || !HasContent(entry)
                || !InteractionsAreConsistent(entry))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasContent(SceneTranslationEntry entry)
        => !string.IsNullOrWhiteSpace(entry.Environment)
           || entry.Subjects.Count > 0 || entry.Groups.Count > 0 || entry.Objects.Count > 0;

    private static bool InteractionsAreConsistent(SceneTranslationEntry entry)
    {
        var ids = entry.Subjects.Select(s => s.Id)
            .Concat(entry.Groups.Select(g => g.Id))
            .Concat(entry.Objects.Select(o => o.Id))
            .ToList();

        return entry.Interactions.All(i =>
            i is not null
            && i.Targets is not null
            && ids.Contains(i.Actor, StringComparer.OrdinalIgnoreCase)
            && i.Targets.All(t => ids.Contains(t, StringComparer.OrdinalIgnoreCase))
            && SceneTranslationFile.PlaceholdersResolve(i.Text, ids));
    }
}
