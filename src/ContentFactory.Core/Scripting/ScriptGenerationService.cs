using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

public class ScriptGenerationService
{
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
    private readonly IGenerationFormatStore _formats;

    public ScriptGenerationService(
        ITextGenerator generator, IdeaService ideas, ChannelService channels, ScriptService scripts,
        IGenerationFormatStore formats)
    {
        _generator = generator;
        _ideas = ideas;
        _channels = channels;
        _scripts = scripts;
        _formats = formats;
    }

    /// <summary>
    /// Genera e salva uno script in bozza (con le scene) per un'idea approvata, nel rispetto del formato del canale.
    /// Se il risultato non rispetta il formato viene fatto un solo nuovo tentativo, indicando al modello i problemi trovati.
    /// </summary>
    /// <param name="sourceJobId">Job che richiede la generazione, se presente: viene registrato sullo script.</param>
    /// <exception cref="KeyNotFoundException">Idea o canale inesistente.</exception>
    /// <exception cref="TextGenerationException">Errore del provider o JSON non interpretabile (nessun nuovo tentativo).</exception>
    /// <exception cref="ScriptValidationException">
    /// Idea non approvata, formato del canale inesistente o non attivo, risultato non conforme al formato
    /// anche dopo il nuovo tentativo, o contenuto non valido. In tutti i casi nulla viene salvato.
    /// </exception>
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

        var format = await ResolveFormatAsync(channel, cancellationToken);
        var prompt = ScriptPromptBuilder.Build(channel, idea, format);

        var generated = await RequestScriptAsync(prompt.System, prompt.User, cancellationToken);
        var validation = ScriptFormatValidator.Validate(ToTransientScript(ideaId, generated), format);

        if (!validation.IsValid)
        {
            // Un solo nuovo tentativo, con i problemi riscontrati come indicazioni correttive.
            var retryUser = BuildRetryPrompt(prompt.User, validation);
            generated = await RequestScriptAsync(prompt.System, retryUser, cancellationToken);
            validation = ScriptFormatValidator.Validate(ToTransientScript(ideaId, generated), format);

            if (!validation.IsValid)
            {
                throw new ScriptValidationException(
                    validation.Issues[0].Field,
                    "Il modello non ha prodotto uno script conforme al formato dopo un nuovo tentativo:" +
                    Environment.NewLine + validation.ToText());
            }
        }

        // Unico salvataggio: avviene solo dopo la validazione di formato.
        return await _scripts.CreateAsync(
            ideaId, generated.Title, generated.Hook, ToSceneInputs(generated), sourceJobId, cancellationToken);
    }

    /// <summary>Nessun formato configurato → formato di sistema; formato configurato ma inutilizzabile → errore.</summary>
    private async Task<GenerationFormat> ResolveFormatAsync(Channel channel, CancellationToken cancellationToken)
    {
        if (channel.DefaultFormatId is not { } formatId)
        {
            return GenerationFormat.Default;
        }

        var format = await _formats.GetByIdAsync(formatId, cancellationToken)
                     ?? throw new ScriptValidationException(
                         nameof(Channel.DefaultFormatId),
                         $"Il formato di generazione {formatId} del canale non esiste.");

        if (!format.IsActive)
        {
            throw new ScriptValidationException(
                nameof(Channel.DefaultFormatId),
                $"Il formato di generazione \"{format.Name}\" del canale non è attivo.");
        }

        return format;
    }

    private async Task<GeneratedScript> RequestScriptAsync(
        string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        var json = await _generator.GenerateJsonAsync(systemPrompt, userPrompt, ResponseSchema, cancellationToken);
        return Parse(json);
    }

    private static string BuildRetryPrompt(string userPrompt, ScriptFormatValidationResult validation)
        => userPrompt + Environment.NewLine + Environment.NewLine +
           "CORREZIONI RICHIESTE" + Environment.NewLine +
           "Il tentativo precedente non rispetta i vincoli di formato:" + Environment.NewLine +
           validation.ToText() + Environment.NewLine +
           "Genera di nuovo lo script completo correggendo questi problemi.";

    // Nessuna correzione dei valori: validator e ScriptService decidono se lo script è accettabile.
    private static List<SceneInput> ToSceneInputs(GeneratedScript generated)
        => (generated.Scenes ?? new List<GeneratedScene>())
            .Select(s => new SceneInput(
                s.Narration ?? string.Empty,
                s.VisualDescription ?? string.Empty,
                s.EstimatedDurationSeconds))
            .ToList();

    // Script non persistito, usato solo per la verifica di formato (la data non viene letta dal validator).
    private static Script ToTransientScript(int ideaId, GeneratedScript generated)
    {
        var script = new Script(ideaId, generated.Title ?? string.Empty, generated.Hook ?? string.Empty, DateTime.UnixEpoch);
        script.ReplaceScenes(ToSceneInputs(generated), DateTime.UnixEpoch);
        return script;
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
