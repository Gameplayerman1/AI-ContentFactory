using System.Text.Json;
using ContentFactory.Core.Ai;

namespace ContentFactory.Core.Images;

/// <summary>
/// Traduce in inglese, con <b>una sola chiamata</b> al generatore di testo, le descrizioni visive di tutte le scene
/// di uno script (schema v2): catalogo canonico dei personaggi e, per ogni scena, personaggi presenti, azioni e
/// ambiente, colori e illuminazione richiesti. Generico: nessuna regola per nicchie. Non salva nulla e non ripiega
/// mai sul testo originale.
/// </summary>
public class SceneDescriptionTranslator
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ITextGenerator _generator;

    public SceneDescriptionTranslator(ITextGenerator generator)
    {
        _generator = generator;
    }

    /// <exception cref="TextGenerationException">
    /// Errore del provider, JSON non interpretabile, risposta che non copre esattamente le scene richieste,
    /// catalogo non valido o scena che cita un personaggio assente dal catalogo.
    /// </exception>
    public async Task<SceneDescriptionTranslation> TranslateAsync(
        IReadOnlyList<SceneDescriptionInput> scenes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        if (scenes.Count == 0)
        {
            throw new ArgumentException("Serve almeno una scena da tradurre.", nameof(scenes));
        }

        var prompt = SceneDescriptionTranslationPrompt.Build(scenes);

        var json = await _generator.GenerateJsonAsync(
            prompt.System, prompt.User, SceneDescriptionTranslationPrompt.ResponseSchema, cancellationToken);

        return Validate(Parse(json), scenes);
    }

    private static SceneDescriptionTranslation Validate(
        GeneratedTranslation generated, IReadOnlyList<SceneDescriptionInput> expected)
    {
        var catalog = BuildCatalog(generated.Characters);

        var returned = generated.Scenes ?? new List<GeneratedScene>();

        var byOrder = new Dictionary<int, GeneratedScene>();
        foreach (var scene in returned)
        {
            if (string.IsNullOrWhiteSpace(scene.Description))
            {
                throw Invalid($"la scena {scene.Order} non ha una descrizione");
            }

            if (!byOrder.TryAdd(scene.Order, scene))
            {
                throw Invalid($"la scena {scene.Order} compare più volte");
            }
        }

        var scenes = new List<TranslatedScene>(expected.Count);
        foreach (var input in expected)
        {
            if (!byOrder.TryGetValue(input.Order, out var scene))
            {
                throw Invalid($"manca la scena {input.Order}");
            }

            scenes.Add(new TranslatedScene(
                input.Order,
                ResolveCharacters(input.Order, scene.Characters, catalog),
                scene.Description!.Trim(),
                scene.Colors?.Trim() ?? string.Empty,
                scene.Lighting?.Trim() ?? string.Empty));
        }

        if (byOrder.Count != expected.Count)
        {
            throw Invalid("sono presenti scene non richieste");
        }

        return new SceneDescriptionTranslation(catalog, scenes);
    }

    // Le voci senza nome o senza descrizione sono scartate (nessuna scena potrebbe citarle);
    // due personaggi con lo stesso nome renderebbero ambiguo il riferimento.
    private static List<CharacterDescription> BuildCatalog(List<GeneratedCharacter>? generated)
    {
        var catalog = new List<CharacterDescription>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var character in generated ?? new List<GeneratedCharacter>())
        {
            var name = character.Name?.Trim() ?? string.Empty;
            var description = character.Description?.Trim() ?? string.Empty;

            if (name.Length == 0 || description.Length == 0)
            {
                continue;
            }

            if (!names.Add(name))
            {
                throw Invalid($"il personaggio \"{name}\" è definito più volte nel catalogo");
            }

            catalog.Add(new CharacterDescription(name, description));
        }

        return catalog;
    }

    // Solo nomi del catalogo (anche con maiuscole diverse: si usa l'ortografia del catalogo), senza ripetizioni.
    private static List<string> ResolveCharacters(
        int order, List<string?>? requested, IReadOnlyList<CharacterDescription> catalog)
    {
        var resolved = new List<string>();

        foreach (var raw in requested ?? new List<string?>())
        {
            var name = raw?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                continue;
            }

            var match = catalog.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                        ?? throw Invalid($"la scena {order} cita il personaggio \"{name}\", che non è nel catalogo");

            if (!resolved.Contains(match.Name))
            {
                resolved.Add(match.Name);
            }
        }

        return resolved;
    }

    private static TextGenerationException Invalid(string reason)
        => new($"La traduzione delle descrizioni non è valida: {reason}. Riprova.");

    private static GeneratedTranslation Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<GeneratedTranslation>(json, JsonOptions)
                   ?? throw new TextGenerationException("La traduzione delle descrizioni è vuota. Riprova.");
        }
        catch (JsonException ex)
        {
            throw new TextGenerationException(
                "La risposta del modello per la traduzione delle descrizioni non è un JSON valido. Riprova.", ex);
        }
    }

    private sealed record GeneratedTranslation(List<GeneratedCharacter>? Characters, List<GeneratedScene>? Scenes);

    private sealed record GeneratedCharacter(string? Name, string? Description);

    private sealed record GeneratedScene(
        int Order, List<string?>? Characters, string? Description, string? Colors, string? Lighting);
}
