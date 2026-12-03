using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

public class ScriptGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Parametri della sola generazione degli script: finestra di contesto ampia (prompt e risposta strutturata non
    /// devono superarla, altrimenti Ollama scarta l'inizio del prompt) e temperatura più bassa per un cast stabile.
    /// Nessun seed fisso. Gli altri usi di <see cref="ITextGenerator"/> restano ai default del provider.
    /// </summary>
    public static readonly TextGenerationOptions GenerationOptions = new(NumCtx: 8192, Temperature: 0.4);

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

        // La descrizione visiva composta non viene mai troncata: se non sta nel limite, l'errore è esplicito.
        var scenes = ToSceneInputs(generated);
        EnsureVisualDescriptionsFit(scenes);

        // Unico salvataggio: avviene solo dopo la validazione di formato.
        return await _scripts.CreateAsync(ideaId, generated.Title, generated.Hook, scenes, sourceJobId, cancellationToken);
    }

    private static void EnsureVisualDescriptionsFit(IReadOnlyList<SceneInput> scenes)
    {
        for (var i = 0; i < scenes.Count; i++)
        {
            var length = scenes[i].VisualDescription.Trim().Length;
            if (length > Scene.VisualDescriptionMaxLength)
            {
                throw new ScriptValidationException(
                    $"Scenes[{i}].{nameof(Scene.VisualDescription)}",
                    $"Scena {i + 1}: la descrizione visiva composta dalla regia è di {length} caratteri e supera " +
                    $"il limite di {Scene.VisualDescriptionMaxLength}. Nessun dettaglio è stato troncato: " +
                    "rigenera lo script o accorcia i campi di regia.");
            }
        }
    }

    /// <summary>Nessun formato configurato → formato di sistema; formato configurato ma inutilizzabile → errore.</summary>
    private async Task<GenerationFormat> ResolveFormatAsync(Channel channel, CancellationToken cancellationToken)
    {
        var resolution = await GenerationFormatResolver.ResolveAsync(channel, _formats, cancellationToken);

        return resolution.Format
               ?? throw new ScriptValidationException(nameof(Channel.DefaultFormatId), resolution.Problem!);
    }

    private async Task<GeneratedScript> RequestScriptAsync(
        string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        var json = await _generator.GenerateJsonAsync(
            systemPrompt, userPrompt, ScriptResponseSchema.Json, cancellationToken, GenerationOptions);
        return Parse(json);
    }

    private static string BuildRetryPrompt(string userPrompt, ScriptFormatValidationResult validation)
        => userPrompt + Environment.NewLine + Environment.NewLine +
           "CORREZIONI RICHIESTE" + Environment.NewLine +
           "Il tentativo precedente non rispetta i vincoli di formato:" + Environment.NewLine +
           validation.ToText() + Environment.NewLine +
           "Genera di nuovo lo script completo correggendo questi problemi.";

    // Nessuna correzione dei valori: validator e ScriptService decidono se lo script è accettabile.
    // La regia di ogni scena diventa la sua VisualDescription (stringa); i tratti del cast sono riutilizzati dal codice.
    private static List<SceneInput> ToSceneInputs(GeneratedScript generated)
    {
        var cast = ToCast(generated.Cast);
        var scenes = (generated.Scenes ?? new List<GeneratedScene?>())
            .Select(s => s ?? new GeneratedScene(null, null, 0, null, null, null, null))
            .ToList();

        var result = new List<SceneInput>(scenes.Count);
        foreach (var scene in scenes)
        {
            var direction = ToDirectedScene(scene);

            // Risposte senza regia strutturata (formato precedente): vale la descrizione visiva così com'è.
            var visual = direction.IsEmpty && !string.IsNullOrWhiteSpace(scene.VisualDescription)
                ? scene.VisualDescription
                : SceneDirectionComposer.Compose(cast, direction);

            result.Add(new SceneInput(scene.Narration ?? string.Empty, visual, scene.EstimatedDurationSeconds));
        }

        return result;
    }

    private static List<CastMember> ToCast(List<GeneratedCastMember?>? generated)
        => (generated ?? new List<GeneratedCastMember?>())
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new CastMember(
                c!.Name!.Trim(),
                (c.IdentifyingTraits ?? new List<string?>()).Select(t => t ?? string.Empty).ToList()))
            .ToList();

    private static DirectedScene ToDirectedScene(GeneratedScene scene)
        => new(
            scene.Event ?? string.Empty,
            scene.Shot ?? string.Empty,
            scene.Composition ?? string.Empty,
            scene.Setting ?? string.Empty);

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

    private sealed record GeneratedScript(
        string? Title, string? Hook, List<GeneratedCastMember?>? Cast, List<GeneratedScene?>? Scenes);

    private sealed record GeneratedCastMember(string? Name, List<string?>? IdentifyingTraits);

    // VisualDescription non fa parte dello schema richiesto: serve solo a leggere risposte nel formato precedente.
    private sealed record GeneratedScene(
        string? Narration, string? VisualDescription, int EstimatedDurationSeconds, string? Event, string? Shot,
        string? Composition, string? Setting);
}
