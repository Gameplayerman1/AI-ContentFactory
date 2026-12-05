using System.Text.Json.Nodes;

namespace ContentFactory.Core.Scripting;

/// <summary>
/// Schemi JSON delle risposte del modello. La generazione di uno script avviene in due fasi, ciascuna con un compito
/// piccolo:
/// <list type="number">
/// <item><see cref="Json"/> — la storia: titolo, hook, cast (soggetti, oggetti e luoghi ricorrenti con pochi tratti
/// visivi) e, per ogni scena, narrazione, durata, evento visivo, soggetti presenti e luogo.</item>
/// <item><see cref="SceneJson"/> — la regia di una sola scena (inquadratura a valori chiusi, un elemento per soggetto
/// presente, ambiente), richiesta scena per scena.</item>
/// </list>
/// Queste strutture esistono solo nelle risposte interne: lo script salvato contiene soltanto la descrizione visiva
/// composta dal codice.
/// </summary>
public static class ScriptResponseSchema
{
    /// <summary>Fase 1: storia, cast e, per scena, narrazione, durata ed evento visivo.</summary>
    public const string Json = """
        {
          "type": "object",
          "properties": {
            "title": { "type": "string" },
            "hook": { "type": "string" },
            "cast": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "identifyingTraits": { "type": "array", "items": { "type": "string" } }
                },
                "required": ["name", "identifyingTraits"]
              }
            },
            "scenes": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "narration": { "type": "string" },
                  "estimatedDurationSeconds": { "type": "integer" },
                  "event": { "type": "string" },
                  "present": { "type": "array", "items": { "type": "string" } },
                  "location": { "type": "string" }
                },
                "required": ["narration", "estimatedDurationSeconds", "event", "present", "location"]
              }
            }
          },
          "required": ["title", "hook", "cast", "scenes"]
        }
        """;

    /// <summary>
    /// Fase 2: regia di una scena. Inquadratura a tre valori chiusi, un elemento per soggetto presente (il soggetto è
    /// scelto tra i nomi indicati, la profondità è un valore chiuso, il testo è libero) e l'ambiente.
    /// Lo schema è costruito per scena perché i soggetti ammessi sono quelli presenti in quella scena.
    /// </summary>
    /// <param name="presentNames">Nomi dei soggetti presenti nella scena (se vuoto, nessun elemento è ammesso).</param>
    public static string SceneJson(IReadOnlyList<string> presentNames)
    {
        ArgumentNullException.ThrowIfNull(presentNames);

        var names = presentNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        JsonObject Enum(IEnumerable<string> values) => new()
        {
            ["type"] = "string",
            ["enum"] = new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray())
        };

        JsonArray Required(params string[] fields)
            => new(fields.Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());

        var shot = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["distance"] = Enum(SceneDirectionVocabulary.Distances),
                ["angle"] = Enum(SceneDirectionVocabulary.Angles),
                ["orientation"] = Enum(SceneDirectionVocabulary.Orientations)
            },
            ["required"] = Required("distance", "angle", "orientation")
        };

        var element = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["subject"] = names.Count > 0 ? Enum(names) : new JsonObject { ["type"] = "string" },
                ["text"] = new JsonObject { ["type"] = "string" }
            },
            ["required"] = Required("subject", "text")
        };

        var elements = new JsonObject { ["type"] = "array", ["items"] = element };
        if (names.Count == 0)
        {
            elements["maxItems"] = 0;
        }
        else
        {
            elements["minItems"] = 1;
            elements["maxItems"] = names.Count;
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["shot"] = shot,
                ["elements"] = elements,
                ["setting"] = new JsonObject { ["type"] = "string" }
            },
            ["required"] = Required("shot", "elements", "setting")
        };

        return schema.ToJsonString();
    }
}
