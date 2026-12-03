namespace ContentFactory.Core.Scripting;

/// <summary>
/// Schema JSON della risposta del modello per la generazione di uno script. Volutamente piccolo: per ogni scena il
/// modello prende solo quattro decisioni visive (evento, inquadratura, composizione, ambiente) e per ogni soggetto
/// ricorrente elenca pochi tratti identificativi. L'ordine delle proprietà guida la generazione: prima il cast, poi le
/// scene; in ogni scena prima narrazione e durata, poi l'evento da mostrare e come. Questa struttura esiste solo nella
/// risposta interna: lo script salvato contiene soltanto la descrizione visiva composta dal codice.
/// </summary>
public static class ScriptResponseSchema
{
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
                  "shot": { "type": "string" },
                  "composition": { "type": "string" },
                  "setting": { "type": "string" }
                },
                "required": ["narration", "estimatedDurationSeconds", "event", "shot", "composition", "setting"]
              }
            }
          },
          "required": ["title", "hook", "cast", "scenes"]
        }
        """;
}
