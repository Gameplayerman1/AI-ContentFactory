using System.Text;

namespace ContentFactory.Core.Images;

/// <summary>Descrizione visiva di una scena, come scritta nello script (qualsiasi lingua).</summary>
public sealed record SceneDescriptionInput(int Order, string Description);

/// <summary>Personaggio del catalogo canonico: nome e descrizione fisica breve in inglese (solo tratti visibili).</summary>
public sealed record CharacterDescription(string Name, string Description);

/// <summary>Scena tradotta (schema v2), con le parti separate per poterle comporre in modo controllato.</summary>
/// <param name="Characters">Nomi dei personaggi presenti, solo tra quelli del catalogo canonico (vuoto se nessuno).</param>
/// <param name="Description">Azioni e ambiente, senza le caratteristiche fisiche dei personaggi.</param>
/// <param name="Colors">Colori richiesti esplicitamente dalla scena per ambiente e oggetti (vuoto se nessuno).</param>
/// <param name="Lighting">Illuminazione richiesta esplicitamente dalla scena (vuoto se nessuna).</param>
public sealed record TranslatedScene(
    int Order, IReadOnlyList<string> Characters, string Description, string Colors, string Lighting);

/// <summary>Esito della traduzione di tutte le scene di uno script.</summary>
public sealed record SceneDescriptionTranslation(
    IReadOnlyList<CharacterDescription> Characters, IReadOnlyList<TranslatedScene> Scenes);

/// <summary>Coppia di prompt (di sistema e utente) per la traduzione delle descrizioni delle scene.</summary>
public sealed record TranslationPrompt(string System, string User);

/// <summary>
/// Prompt che trasforma le descrizioni visive di <b>tutte</b> le scene in dati strutturati in inglese per un modello
/// di immagini: un catalogo canonico dei personaggi e, per ogni scena, personaggi presenti, azioni e ambiente, colori
/// e illuminazione richiesti. Funzione pura e generica: nessun riferimento a nicchie, stili o piattaforme.
/// Le istruzioni sono interamente in inglese.
/// </summary>
public static class SceneDescriptionTranslationPrompt
{
    /// <summary>
    /// Da incrementare quando cambiano le istruzioni o lo schema: rende non riutilizzabili le traduzioni salvate.
    /// 1 = una didascalia per scena; 2 = schema strutturato (catalogo personaggi, personaggi per scena, colori, luce).
    /// </summary>
    public const int Version = 2;

    /// <summary>Schema JSON della risposta: prima il catalogo, poi le scene (il modello fissa i personaggi prima di usarli).</summary>
    public const string ResponseSchema = """
        {
          "type": "object",
          "properties": {
            "characters": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"]
              }
            },
            "scenes": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "order": { "type": "integer" },
                  "characters": { "type": "array", "items": { "type": "string" } },
                  "description": { "type": "string" },
                  "colors": { "type": "string" },
                  "lighting": { "type": "string" }
                },
                "required": ["order", "characters", "description", "colors", "lighting"]
              }
            }
          },
          "required": ["characters", "scenes"]
        }
        """;

    private const string SystemPrompt =
        "You prepare the scene descriptions of a short video for a text-to-image model (Stable Diffusion XL). " +
        "Reply only with a JSON object that matches the requested schema, with no extra text.";

    public static TranslationPrompt Build(IReadOnlyList<SceneDescriptionInput> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        var user = new StringBuilder();

        user.AppendLine("Below are the visual descriptions of ALL the scenes of one video script, in order. " +
                        "They may be written in any language. Read them together before answering.");
        user.AppendLine();
        user.AppendLine("SCENES");
        foreach (var scene in scenes)
        {
            user.AppendLine($"Scene {scene.Order}: {OneLine(scene.Description)}");
        }

        user.AppendLine();
        user.AppendLine("TASK");
        user.AppendLine("Return a JSON object with two parts.");
        user.AppendLine();
        user.AppendLine("1. \"characters\": the canonical catalog. List every individual character that appears in any " +
                        "scene (a person, an animal, a creature, or an object that acts as a character), whether it " +
                        "appears once or many times. A group or crowd without individual identity is not a character. " +
                        "For each character give:");
        user.AppendLine("   - \"name\": the name used in the text, or a short label if it has none. Names must be unique.");
        user.AppendLine("   - \"description\": ONE short canonical description in English made only of visible, " +
                        "distinctive physical features: first what kind of subject it is (for example its species or " +
                        "role), then its most distinctive visible traits, such as the colors of its body parts, its " +
                        "size, its clothing and its accessories. Write a compact tag-like phrase, not a sentence. " +
                        "No personality, mood, expression, behavior or backstory. Each character must be visually " +
                        "distinguishable from the others. Use only features stated in the descriptions: never invent " +
                        "features or characters, and never merge different characters.");
        user.AppendLine();
        user.AppendLine("2. \"scenes\": one entry per scene, with the same \"order\" number and in the same order. " +
                        "For each scene give:");
        user.AppendLine("   - \"characters\": the names of the catalog characters present in the scene, written " +
                        "exactly as in the catalog. Use an empty array if the scene has no characters. Never list a " +
                        "name that is not in the catalog.");
        user.AppendLine("   - \"description\": the actions and the environment of the scene, in natural English: what " +
                        "the characters do, their poses and visible facial expressions, the setting, the objects and " +
                        "the visible background. Do NOT repeat the physical features of the catalog characters (they " +
                        "are added separately): refer to each one only by its kind (for example \"the rabbit\"), and " +
                        "if two characters share the same kind, tell them apart with one visible feature (for " +
                        "example \"the rabbit with the blue bow\"). Never use a character's name.");
        user.AppendLine("   - \"colors\": the colors that the scene explicitly requires for the environment or the " +
                        "objects (for example a garden described as completely gray), as a short English phrase. Do " +
                        "not repeat the colors of the characters' own features. Use an empty string if the scene " +
                        "states none.");
        user.AppendLine("   - \"lighting\": the lighting that the scene explicitly requires (time of day, light " +
                        "source, brightness), as a short English phrase. Use an empty string if the scene states none.");
        user.AppendLine();
        user.AppendLine("Rules for every field:");
        user.AppendLine("   - Be visually concrete and precise: write only things that an image can show. No " +
                        "narration, no opinions, no abstract atmosphere, no references to other scenes (such as " +
                        "\"the same as before\"), no text to be written inside the image, no quotes.");
        user.AppendLine("   - Do not translate word by word: rephrase so that an image model can understand it.");
        user.AppendLine("   - Do not add characters, colors, lighting or environmental details that are not in the " +
                        "original description.");
        user.AppendLine("   - Do not mention the art style or the rendering technique: they are added separately.");
        user.AppendLine("Include every scene, even a short one.");

        return new TranslationPrompt(SystemPrompt, user.ToString().TrimEnd());
    }

    // Una descrizione su più righe non deve poter confondere l'elenco delle scene.
    private static string OneLine(string value)
        => string.Join(' ', (value ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
