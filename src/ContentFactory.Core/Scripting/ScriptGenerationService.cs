using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

public class ScriptGenerationService
{
    private const string SystemPrompt =
        "Sei uno sceneggiatore esperto di YouTube Shorts. " +
        "Rispondi esclusivamente con un oggetto JSON conforme allo schema richiesto, senza testo aggiuntivo.";

    private const string ResponseSchema = """
        {
          "type": "object",
          "properties": {
            "title": { "type": "string" },
            "hook": { "type": "string" },
            "scenes": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "narration": { "type": "string" },
                  "visualDescription": { "type": "string" },
                  "estimatedDurationSeconds": { "type": "integer" }
                },
                "required": ["narration", "visualDescription", "estimatedDurationSeconds"]
              }
            }
          },
          "required": ["title", "hook", "scenes"]
        }
        """;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ITextGenerator _generator;
    private readonly IdeaService _ideas;
    private readonly ChannelService _channels;
    private readonly ScriptService _scripts;

    public ScriptGenerationService(
        ITextGenerator generator, IdeaService ideas, ChannelService channels, ScriptService scripts)
    {
        _generator = generator;
        _ideas = ideas;
        _channels = channels;
        _scripts = scripts;
    }

    /// <summary>Genera e salva uno script in bozza (con le scene) per un'idea approvata.</summary>
    /// <param name="sourceJobId">Job che richiede la generazione, se presente: viene registrato sullo script.</param>
    /// <exception cref="KeyNotFoundException">Idea o canale inesistente.</exception>
    /// <exception cref="TextGenerationException">Errore del provider o JSON non interpretabile.</exception>
    /// <exception cref="ScriptValidationException">Idea non approvata o contenuto generato non valido (nulla viene salvato).</exception>
    public async Task<Script> GenerateAsync(
        int ideaId, CancellationToken cancellationToken = default, int? sourceJobId = null)
    {
        var idea = await _ideas.GetAsync(ideaId, cancellationToken)
                   ?? throw new KeyNotFoundException($"Idea {ideaId} non trovata.");

        // Controllo anticipato: evita una generazione lunga che verrebbe poi scartata.
        if (idea.Status != IdeaStatus.Approved)
        {
            throw new ScriptValidationException(nameof(Script.IdeaId), "L'idea deve essere approvata.");
        }

        var channel = await _channels.GetAsync(idea.ChannelId, cancellationToken)
                      ?? throw new KeyNotFoundException($"Canale {idea.ChannelId} non trovato.");

        var json = await _generator.GenerateJsonAsync(
            SystemPrompt, BuildUserPrompt(channel, idea), ResponseSchema, cancellationToken);

        var generated = Parse(json);

        // Nessuna correzione dei valori: la validazione di ScriptService decide se lo script è accettabile.
        var scenes = (generated.Scenes ?? new List<GeneratedScene>())
            .Select(s => new SceneInput(
                s.Narration ?? string.Empty,
                s.VisualDescription ?? string.Empty,
                s.EstimatedDurationSeconds))
            .ToList();

        return await _scripts.CreateAsync(
            ideaId, generated.Title, generated.Hook, scenes, sourceJobId, cancellationToken);
    }

    private static string BuildUserPrompt(Channel channel, Idea idea)
    {
        var tone = string.IsNullOrWhiteSpace(channel.Tone) ? "non specificato" : channel.Tone;
        var description = string.IsNullOrWhiteSpace(idea.Description) ? "nessuna" : idea.Description;

        return $"""
            Crea lo script completo di uno YouTube Short a partire dall'idea seguente.

            Canale: {channel.Name}
            Nicchia: {channel.Niche}
            Tono e linee guida: {tone}
            Lingua dei testi (codice): {channel.Language}

            Idea: {idea.Title}
            Descrizione: {description}

            Requisiti:
            - Scrivi tutti i testi nella lingua indicata.
            - Titolo: massimo 100 caratteri.
            - Hook: una frase che cattura l'attenzione nei primi 3 secondi, massimo 200 caratteri.
            - Da 5 a 8 scene, in ordine cronologico.
            - Ogni scena ha una narrazione (il testo letto dalla voce), una descrizione visiva (cosa si vede a schermo) e una durata in secondi, intera, tra 3 e 10.
            - Durata totale non superiore a 60 secondi.
            """;
    }

    private static GeneratedScript Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<GeneratedScript>(json, JsonOptions)
                   ?? throw new TextGenerationException("La risposta del modello è vuota. Riprova.");
        }
        catch (JsonException ex)
        {
            throw new TextGenerationException("La risposta del modello non è un JSON valido. Riprova.", ex);
        }
    }

    private sealed record GeneratedScript(string? Title, string? Hook, List<GeneratedScene>? Scenes);

    private sealed record GeneratedScene(string? Narration, string? VisualDescription, int EstimatedDurationSeconds);
}