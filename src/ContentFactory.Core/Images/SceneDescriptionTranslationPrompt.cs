using System.Text;

namespace ContentFactory.Core.Images;

/// <summary>Descrizione visiva di una scena, come scritta nello script (qualsiasi lingua).</summary>
public sealed record SceneDescriptionInput(int Order, string Description);

/// <summary>
/// Soggetto visivo ricorrente del catalogo dello script: qualunque cosa con una propria identità (una persona, un
/// animale, un veicolo, un dispositivo, una creatura…). Il catalogo è l'unico posto in cui vive il suo aspetto.
/// </summary>
/// <param name="Id">Identificatore univoco nel catalogo, usato dalle scene per riferirsi al soggetto.</param>
/// <param name="Name">Nome usato nel testo originale, o etichetta breve.</param>
/// <param name="Ref">Nome comune di categoria (1-3 parole), univoco nel catalogo, usato per i riferimenti.</param>
/// <param name="Traits">Tratti visibili atomici (colore incluso nel tratto cui appartiene), dal più identificativo.</param>
public sealed record SubjectDescription(string Id, string Name, string Ref, IReadOnlyList<string> Traits);

/// <summary>Soggetto del catalogo presente in una scena, con posizione e azione propria (senza aspetto né altri soggetti).</summary>
public sealed record SceneSubjectEntry(string Id, string Position, string Action);

/// <summary>Gruppo visivo di una scena (folla, fila, insieme di elementi) senza identificazione individuale dei componenti.</summary>
/// <param name="Count">Quantità come indicata nel testo (vuoto se non indicata).</param>
public sealed record SceneGroup(
    string Id, string Ref, string Count, IReadOnlyList<string> Traits, string Position, string Action);

/// <summary>Oggetto di una scena da mostrare o a cui altri elementi fanno riferimento.</summary>
public sealed record SceneObject(string Id, string Ref, IReadOnlyList<string> Traits, string Position);

/// <summary>
/// Relazione tra elementi della scena, descritta una sola volta: chi agisce, su quali elementi, e il testo con
/// segnaposto <c>{id}</c> al posto dei riferimenti.
/// </summary>
public sealed record SceneInteraction(string Actor, IReadOnlyList<string> Targets, string Text);

/// <summary>Scena tradotta (schema v4): identità, azioni, relazioni, ambiente e luce restano separati.</summary>
/// <param name="Framing">Inquadratura e disposizione generale, solo se indicate.</param>
/// <param name="Environment">Ambientazione e sfondo, senza i soggetti, i gruppi e gli oggetti elencati a parte.</param>
/// <param name="Palette">Schema di colori dell'intera scena, solo se esplicito (con evidenza); altrimenti vuoto.</param>
/// <param name="Lighting">Illuminazione, solo se esplicita (con evidenza); altrimenti vuoto.</param>
/// <param name="Avoid">Esclusioni esplicite (con evidenza), al massimo 3.</param>
public sealed record TranslatedScene(
    int Order,
    string Framing,
    IReadOnlyList<SceneSubjectEntry> Subjects,
    IReadOnlyList<SceneGroup> Groups,
    IReadOnlyList<SceneObject> Objects,
    IReadOnlyList<SceneInteraction> Interactions,
    string Environment,
    string Palette,
    string Lighting,
    IReadOnlyList<string> Avoid);

/// <summary>Esito della traduzione di tutte le scene di uno script.</summary>
public sealed record SceneDescriptionTranslation(
    IReadOnlyList<SubjectDescription> Subjects, IReadOnlyList<TranslatedScene> Scenes);

/// <summary>Coppia di prompt (di sistema e utente) per la traduzione delle descrizioni delle scene.</summary>
public sealed record TranslationPrompt(string System, string User);

/// <summary>
/// Prompt che trasforma le descrizioni visive di <b>tutte</b> le scene in dati strutturati in inglese per un modello
/// di immagini. Funzione pura e completamente generica: nessun esempio, specie, genere o nicchia; solo segnaposto
/// astratti. Le istruzioni sono interamente in inglese.
/// </summary>
public static class SceneDescriptionTranslationPrompt
{
    /// <summary>
    /// Da incrementare quando cambiano le istruzioni o lo schema: rende non riutilizzabili le traduzioni salvate.
    /// 1 = una didascalia per scena; 2 = catalogo di personaggi; 3 = catalogo di soggetti con forma breve libera;
    /// 4 = catalogo con ID, tratti atomici ordinati, gruppi, oggetti, interazioni, luce ed esclusioni con evidenza.
    /// </summary>
    public const int Version = 4;

    /// <summary>Numero massimo di esclusioni per scena.</summary>
    public const int MaxAvoidTerms = 3;

    /// <summary>Numero massimo di errori riportati al modello nel nuovo tentativo.</summary>
    public const int MaxFeedbackIssues = 15;

    /// <summary>Schema JSON della risposta: prima il catalogo, poi le scene.</summary>
    public const string ResponseSchema = """
        {
          "type": "object",
          "properties": {
            "subjects": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "id": { "type": "string" },
                  "name": { "type": "string" },
                  "ref": { "type": "string" },
                  "traits": { "type": "array", "items": { "type": "string" } }
                },
                "required": ["id", "name", "ref", "traits"]
              }
            },
            "scenes": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "order": { "type": "integer" },
                  "framing": { "type": "string" },
                  "subjects": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "id": { "type": "string" },
                        "position": { "type": "string" },
                        "action": { "type": "string" }
                      },
                      "required": ["id"]
                    }
                  },
                  "groups": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "id": { "type": "string" },
                        "ref": { "type": "string" },
                        "count": { "type": "string" },
                        "traits": { "type": "array", "items": { "type": "string" } },
                        "position": { "type": "string" },
                        "action": { "type": "string" }
                      },
                      "required": ["id", "ref"]
                    }
                  },
                  "objects": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "id": { "type": "string" },
                        "ref": { "type": "string" },
                        "traits": { "type": "array", "items": { "type": "string" } },
                        "position": { "type": "string" }
                      },
                      "required": ["id", "ref"]
                    }
                  },
                  "interactions": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "actor": { "type": "string" },
                        "targets": { "type": "array", "items": { "type": "string" } },
                        "text": { "type": "string" }
                      },
                      "required": ["actor", "targets", "text"]
                    }
                  },
                  "environment": { "type": "string" },
                  "palette": {
                    "type": "object",
                    "properties": { "value": { "type": "string" }, "evidence": { "type": "string" } }
                  },
                  "lighting": {
                    "type": "object",
                    "properties": { "value": { "type": "string" }, "evidence": { "type": "string" } }
                  },
                  "avoid": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": { "term": { "type": "string" }, "evidence": { "type": "string" } },
                      "required": ["term", "evidence"]
                    },
                    "maxItems": 3
                  }
                },
                "required": ["order", "subjects", "environment"]
              }
            }
          },
          "required": ["subjects", "scenes"]
        }
        """;

    private const string SystemPrompt =
        "You prepare the scene descriptions of a short video for a text-to-image model. " +
        "Reply only with a JSON object that matches the requested schema, with no extra text.";

    /// <param name="scenes">Descrizioni originali di tutte le scene.</param>
    /// <param name="previousIssues">
    /// Errori della risposta precedente (nuovo tentativo): vengono elencati in fondo al prompt perché il modello li corregga.
    /// </param>
    public static TranslationPrompt Build(
        IReadOnlyList<SceneDescriptionInput> scenes, IReadOnlyList<string>? previousIssues = null)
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
        user.AppendLine("1. \"subjects\": the catalog of the individual recurring visual subjects. A subject is anything " +
                        "with its own identity that appears in the scenes (a person, a vehicle, a device, a being, an " +
                        "object...). A crowd or a set of interchangeable items without individual identity is NOT a " +
                        "subject. For each subject give:");
        user.AppendLine("   - \"id\": a short unique identifier made of letters and digits, such as \"s1\", \"s2\".");
        user.AppendLine("   - \"name\": the name used in the text, or a short label if it has none.");
        user.AppendLine("   - \"ref\": the plain common noun phrase (one to three English words) that names its " +
                        "category. It is used to refer to the subject, so it must be unique in the catalog: if two " +
                        "subjects share a category, add one distinguishing visible feature to each ref. No ids, no " +
                        "proper names.");
        user.AppendLine("   - \"traits\": the visible features of the subject, as short English tag-like phrases, each " +
                        "describing exactly ONE atomic feature. Write a color inside the trait of the feature it " +
                        "belongs to (\"<color> <part>\"), never as a separate list. Order the traits by importance: " +
                        "first the features that identify this subject and tell it apart from every other subject " +
                        "(structure, distinctive parts), then the secondary ones. Visible features only: no " +
                        "personality, mood, expression, behavior or backstory. Use only features stated in the " +
                        "descriptions: never invent features and never merge different subjects.");
        user.AppendLine();
        user.AppendLine("2. \"scenes\": one entry per scene, with the same \"order\" number and in the same order. " +
                        "Never repeat in a scene what is already defined elsewhere. For each scene give:");
        user.AppendLine("   - \"framing\": the framing and general arrangement of the scene, only as far as the " +
                        "original description states or clearly implies. Use an empty string otherwise.");
        user.AppendLine("   - \"subjects\": the catalog subjects present in the scene, each with its \"id\", an optional " +
                        "\"position\" (relative placement, only if stated) and an \"action\": the subject's own pose " +
                        "or movement, freely described, including the parts of the body involved. The action must " +
                        "NOT mention any other subject, group or object, the subject's own name, id or category " +
                        "noun, its physical features, or the setting: whatever involves another element belongs " +
                        "to \"interactions\". List them by position when the description gives it, otherwise in " +
                        "order of appearance. Use an empty array if the scene has no catalog subjects.");
        user.AppendLine("   - \"groups\": visual groups without individual identity (a crowd, a row, a pile...). Each has " +
                        "an \"id\" (such as \"g1\", unique in the scene and different from every subject id), a " +
                        "\"ref\" (noun phrase naming the group), an optional \"count\" exactly as stated, \"traits\" " +
                        "shared by its members (atomic, colors inside the trait), an optional \"position\" and an " +
                        "optional \"action\" of the group as a whole. Use an empty array if there are none.");
        user.AppendLine("   - \"objects\": the notable objects that must be shown or that other elements act on. Each has " +
                        "an \"id\" (such as \"o1\", unique in the scene), a \"ref\", \"traits\" (atomic, colors inside " +
                        "the trait of the feature they belong to) and an optional \"position\". Refs must be unique " +
                        "among the elements of the scene. Generic background belongs to the environment instead.");
        user.AppendLine("   - \"interactions\": the relations between elements of the scene, each described ONCE: " +
                        "\"actor\" is the id of the element that acts, \"targets\" lists the ids of the elements it " +
                        "acts on or toward (at least one), and \"text\" is a short English phrase in which every " +
                        "element is written only as a placeholder in braces, for example \"{id1} <verb> {id2}\". " +
                        "The text contains exactly the placeholders of the actor and of the targets, no names and " +
                        "no category nouns. A mutual relation is written once.");
        user.AppendLine("   - \"environment\": the setting and visible background, without the subjects, groups and " +
                        "objects listed above and without repeating anything stated in the actions.");
        user.AppendLine("   - \"palette\": a color scheme that the original description states for the whole scene. " +
                        "Never build it from the colors of single elements.");
        user.AppendLine("   - \"lighting\": the lighting that the original description states. Never infer it from the " +
                        "setting or the mood.");
        user.AppendLine("   - \"avoid\": at most three things that the original description explicitly says must NOT " +
                        "appear in the image, as {\"term\", \"evidence\"} objects.");
        user.AppendLine();
        user.AppendLine("Evidence rule: \"palette\", \"lighting\" and every \"avoid\" entry need an \"evidence\" field, " +
                        "which must be an exact quotation copied from the original scene description, in its " +
                        "original language, that supports the value. If the description does not state it, leave " +
                        "the value and the evidence empty. Never fill an optional field just to fill it.");
        user.AppendLine();
        user.AppendLine("Rules for every field:");
        user.AppendLine("   - Be visually concrete and precise: write only things that an image can show. No " +
                        "narration, no opinions, no abstract atmosphere, no references to other scenes (such as " +
                        "\"the same as before\"), no text to be written inside the image, no quotes.");
        user.AppendLine("   - Never use a proper name outside the \"name\" fields.");
        user.AppendLine("   - Do not translate word by word: rephrase so that an image model can understand it.");
        user.AppendLine("   - Do not add subjects, objects, colors, lighting or details that are not in the original " +
                        "description.");
        user.AppendLine("   - Do not mention the art style or the rendering technique: they are added separately.");
        user.AppendLine("Include every scene, even a short one.");

        if (previousIssues is { Count: > 0 })
        {
            user.AppendLine();
            user.AppendLine("CORRECTIONS REQUIRED");
            user.AppendLine("Your previous answer was rejected for the reasons below. Answer again with the complete " +
                            "JSON object and fix every one of them:");
            foreach (var issue in previousIssues.Take(MaxFeedbackIssues))
            {
                user.AppendLine($"- {issue}");
            }
        }

        return new TranslationPrompt(SystemPrompt, user.ToString().TrimEnd());
    }

    // Una descrizione su più righe non deve poter confondere l'elenco delle scene.
    private static string OneLine(string value)
        => string.Join(' ', (value ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
