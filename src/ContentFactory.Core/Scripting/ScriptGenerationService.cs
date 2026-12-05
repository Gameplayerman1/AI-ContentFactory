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
    private readonly IScriptGenerationDiagnostics? _diagnostics;

    public ScriptGenerationService(
        ITextGenerator generator, IdeaService ideas, ChannelService channels, ScriptService scripts,
        IGenerationFormatStore formats, IScriptGenerationDiagnostics? diagnostics = null)
    {
        _generator = generator;
        _ideas = ideas;
        _channels = channels;
        _scripts = scripts;
        _formats = formats;
        _diagnostics = diagnostics;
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
        // Diagnostica temporanea: raccoglie le risposte originali del modello e le consegna a generazione conclusa.
        // Non influisce sul risultato: gli errori della diagnostica vengono ignorati e le eccezioni rilanciate intatte.
        var trace = new ScriptGenerationTrace(ideaId, sourceJobId);
        try
        {
            var script = await GenerateCoreAsync(ideaId, cancellationToken, sourceJobId, trace);
            trace.ScriptId = script.Id;
            trace.Outcome = "saved";
            return script;
        }
        catch (Exception ex)
        {
            trace.Outcome = $"failed: {ex.GetType().Name}: {ex.Message}";
            throw;
        }
        finally
        {
            RecordTrace(trace);
        }
    }

    private void RecordTrace(ScriptGenerationTrace trace)
    {
        if (_diagnostics is null || !trace.HasModelOutput)
        {
            return;
        }

        try
        {
            _diagnostics.Record(trace);
        }
        catch
        {
            // La diagnostica non deve mai alterare né interrompere la generazione.
        }
    }

    private async Task<Script> GenerateCoreAsync(
        int ideaId, CancellationToken cancellationToken, int? sourceJobId, ScriptGenerationTrace trace)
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

        var generated = await RequestScriptAsync(prompt.System, prompt.User, trace, 1, cancellationToken);
        var validation = ScriptFormatValidator.Validate(ToTransientScript(ideaId, generated), format);

        if (!validation.IsValid)
        {
            // Un solo nuovo tentativo, con i problemi riscontrati come indicazioni correttive.
            var retryUser = BuildRetryPrompt(prompt.User, validation);
            generated = await RequestScriptAsync(prompt.System, retryUser, trace, 2, cancellationToken);
            validation = ScriptFormatValidator.Validate(ToTransientScript(ideaId, generated), format);

            if (!validation.IsValid)
            {
                throw new ScriptValidationException(
                    validation.Issues[0].Field,
                    "Il modello non ha prodotto uno script conforme al formato dopo un nuovo tentativo:" +
                    Environment.NewLine + validation.ToText());
            }
        }

        // Fase 2: la regia di ogni scena, una richiesta per volta con la scena precedente come riferimento.
        // La descrizione visiva composta non viene mai troncata: se non sta nel limite, l'errore è esplicito.
        var scenes = await DesignScenesAsync(channel, idea, ToCast(generated.Cast), generated, trace, cancellationToken);
        for (var i = 0; i < scenes.Count; i++)
        {
            trace.FinalScenes.Add(new FinalSceneTrace(i + 1, scenes[i].VisualDescription));
        }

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
        string systemPrompt, string userPrompt, ScriptGenerationTrace trace, int attempt,
        CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await _generator.GenerateJsonAsync(
                systemPrompt, userPrompt, ScriptResponseSchema.Json, cancellationToken, GenerationOptions);
        }
        catch (Exception ex)
        {
            trace.Story.Add(new StoryResponseTrace(attempt, null, ex.Message));
            throw;
        }

        trace.Story.Add(new StoryResponseTrace(attempt, json, null));
        return Parse(json);
    }

    private static string BuildRetryPrompt(string userPrompt, ScriptFormatValidationResult validation)
        => userPrompt + Environment.NewLine + Environment.NewLine +
           "CORREZIONI RICHIESTE" + Environment.NewLine +
           "Il tentativo precedente non rispetta i vincoli di formato:" + Environment.NewLine +
           validation.ToText() + Environment.NewLine +
           "Genera di nuovo lo script completo correggendo questi problemi.";

    // Fase 1 → verifica di formato: ogni scena ha come descrizione visiva provvisoria il suo evento (o, per le risposte
    // nel formato precedente, la descrizione visiva così com'è). Nessuna correzione dei valori: validator e
    // ScriptService decidono se lo script è accettabile.
    private static List<SceneInput> ToPreliminarySceneInputs(GeneratedScript generated)
        => ScenesOf(generated)
            .Select(s => new SceneInput(
                s.Narration ?? string.Empty,
                !string.IsNullOrWhiteSpace(s.Event) ? s.Event : s.VisualDescription ?? string.Empty,
                s.EstimatedDurationSeconds))
            .ToList();

    private static List<GeneratedScene> ScenesOf(GeneratedScript generated)
        => (generated.Scenes ?? new List<GeneratedScene?>())
            .Select(s => s ?? new GeneratedScene(null, null, 0, null))
            .ToList();

    /// <summary>
    /// Fase 2: per ogni scena con un evento chiede al modello inquadratura, elementi (uno per soggetto presente) e
    /// ambiente, e compone la descrizione visiva (i tratti del cast sono riutilizzati dal codice, solo nelle frasi dei
    /// soggetti presenti). Le scene senza evento ma con una descrizione visiva (formato precedente) la mantengono così
    /// com'è, senza richieste aggiuntive. Nessun nuovo tentativo per gli errori: un errore del provider interrompe la
    /// generazione senza salvare nulla. Unica eccezione: al massimo <see cref="SceneDirectionChecks.MaxCorrectionsPerScript"/>
    /// richieste di correzione in tutto lo script (una per scena, mai ritentate) per due sole anomalie: un soggetto non
    /// presente citato nel testo (si adotta la nuova risposta) o la stessa inquadratura per tre scene di fila (al
    /// massimo una volta; si adotta solo la nuova inquadratura).
    /// </summary>
    private async Task<List<SceneInput>> DesignScenesAsync(
        Channel channel, Idea idea, IReadOnlyList<CastMember> cast, GeneratedScript generated,
        ScriptGenerationTrace trace, CancellationToken cancellationToken)
    {
        var source = ScenesOf(generated);
        var result = new List<SceneInput>(source.Count);
        var shotKeys = new List<string?>();
        string? previousShot = null;
        string? previousLocation = null;
        var corrections = 0;
        var repeatedShotCorrections = 0;

        for (var i = 0; i < source.Count; i++)
        {
            var scene = source[i];
            var narration = scene.Narration ?? string.Empty;

            if (string.IsNullOrWhiteSpace(scene.Event))
            {
                result.Add(new SceneInput(narration, scene.VisualDescription ?? string.Empty, scene.EstimatedDurationSeconds));
                continue;
            }

            var present = ResolvePresent(cast, scene.Present);
            var location = string.IsNullOrWhiteSpace(scene.Location) ? null : scene.Location.Trim();
            var next = source.Skip(i + 1).Select(s => s.Event).FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
            var request = new SceneDesignRequest(
                i + 1, source.Count, narration, scene.Event.Trim(), present, location, previousShot, previousLocation, next);

            var (direction, rawResponse) = await RequestSceneDirectionAsync(
                channel, idea, cast, request, scene.Event, trace, null, null, cancellationToken);

            if (corrections < SceneDirectionChecks.MaxCorrectionsPerScript)
            {
                // Solo i testi che verranno scritti: gli elementi di soggetti non presenti sono scartati dal composer.
                var absent = SceneDirectionChecks.AbsentCastMentions(
                    cast, present,
                    direction.Elements
                        .Where(e => present.Contains(e.Subject?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                        .Select(e => e.Text),
                    new[] { narration, scene.Event, location });
                // La ripetizione dell'inquadratura ha un tetto proprio (una sola volta): non può consumare il
                // budget che resta ai nomi non presenti.
                var repeated = repeatedShotCorrections < SceneDirectionChecks.MaxRepeatedShotCorrectionsPerScript
                               && SceneDirectionChecks.RepeatsShot(shotKeys, direction.Shot?.Key);

                if (absent.Count > 0 || repeated)
                {
                    corrections++;
                    if (repeated)
                    {
                        repeatedShotCorrections++;
                    }

                    var corrected = request with
                    {
                        AbsentNames = absent,
                        RepeatedShot = repeated ? direction.Shot!.Text : null
                    };

                    // La correzione è un'ottimizzazione: se fallisce si tiene la prima risposta; se riesce, si
                    // accetta il risultato (nessun nuovo controllo, nessun nuovo tentativo). Con nomi non presenti si
                    // adotta l'intera risposta; se il motivo è solo la ripetizione si adotta esclusivamente la nuova
                    // inquadratura, conservando elementi e ambiente della prima risposta.
                    try
                    {
                        var (second, _) = await RequestSceneDirectionAsync(
                            channel, idea, cast, corrected, scene.Event, trace, request.Number, rawResponse,
                            cancellationToken);

                        direction = absent.Count > 0
                            ? second
                            : direction with { Shot = second.Shot is { IsEmpty: false } ? second.Shot : direction.Shot };
                    }
                    catch (TextGenerationException)
                    {
                    }
                }
            }

            result.Add(new SceneInput(
                narration, SceneDirectionComposer.Compose(cast, direction), scene.EstimatedDurationSeconds));

            shotKeys.Add(direction.Shot?.Key);
            previousShot = direction.Shot is { IsEmpty: false } ? direction.Shot.Text : null;
            previousLocation = location;
        }

        return result;
    }

    // Nomi del cast indicati come presenti: scritti come nel cast, senza duplicati; i nomi sconosciuti sono scartati.
    private static List<string> ResolvePresent(IReadOnlyList<CastMember> cast, List<string?>? present)
    {
        var resolved = new List<string>();
        foreach (var raw in present ?? new List<string?>())
        {
            var match = cast.FirstOrDefault(c => string.Equals(c.Name, raw?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null && !resolved.Contains(match.Name, StringComparer.OrdinalIgnoreCase))
            {
                resolved.Add(match.Name);
            }
        }

        return resolved;
    }

    // correctedScene: numero della scena se questa è una richiesta di correzione (originalResponse = risposta che l'ha
    // motivata); null per la richiesta iniziale. Restituisce anche la risposta originale del modello (per la diagnostica).
    private async Task<(DirectedScene Direction, string Raw)> RequestSceneDirectionAsync(
        Channel channel, Idea idea, IReadOnlyList<CastMember> cast, SceneDesignRequest request, string sceneEvent,
        ScriptGenerationTrace trace, int? correctedScene, string? originalResponse,
        CancellationToken cancellationToken)
    {
        var prompt = ScriptPromptBuilder.BuildScene(channel, idea, cast, request);
        var isCorrection = correctedScene is not null;

        string json;
        try
        {
            json = await _generator.GenerateJsonAsync(
                prompt.System, prompt.User, ScriptResponseSchema.SceneJson(request.Present), cancellationToken,
                GenerationOptions);
        }
        catch (Exception ex)
        {
            trace.SceneCalls.Add(SceneCall(request, isCorrection, originalResponse, null, ex.Message));
            throw;
        }

        trace.SceneCalls.Add(SceneCall(request, isCorrection, originalResponse, json, null));

        GeneratedSceneDesign design;
        try
        {
            design = JsonSerializer.Deserialize<GeneratedSceneDesign>(json, JsonOptions)
                     ?? throw new TextGenerationException("La risposta del modello per la scena è vuota. Riprova.");
        }
        catch (JsonException ex)
        {
            throw new TextGenerationException("La risposta del modello per la scena non è un JSON valido. Riprova.", ex);
        }

        var elements = (design.Elements ?? new List<GeneratedSceneElement?>())
            .Where(e => e is not null)
            .Select(e => new SceneElement(e!.Subject, e.Text))
            .ToList();

        var directed = new DirectedScene(
            sceneEvent,
            design.Shot is null ? null : SceneShot.FromModel(design.Shot.Distance, design.Shot.Angle, design.Shot.Orientation),
            request.Present,
            elements,
            design.Setting ?? string.Empty);

        return (directed, json);
    }

    // Voce di diagnostica per una chiamata di fase 2 (per le correzioni: motivo e risposta originale).
    private static SceneCallTrace SceneCall(
        SceneDesignRequest request, bool isCorrection, string? originalResponse, string? response, string? error)
        => isCorrection
            ? new SceneCallTrace(
                request.Number, "correction", request.Present, response, error,
                request.AbsentNames ?? Array.Empty<string>(), request.RepeatedShot, originalResponse)
            : new SceneCallTrace(request.Number, "initial", request.Present, response, error);

    private static List<CastMember> ToCast(List<GeneratedCastMember?>? generated)
        => (generated ?? new List<GeneratedCastMember?>())
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new CastMember(
                c!.Name!.Trim(),
                (c.IdentifyingTraits ?? new List<string?>()).Select(t => t ?? string.Empty).ToList()))
            .ToList();

    // Script non persistito, usato solo per la verifica di formato (la data non viene letta dal validator).
    private static Script ToTransientScript(int ideaId, GeneratedScript generated)
    {
        var script = new Script(ideaId, generated.Title ?? string.Empty, generated.Hook ?? string.Empty, DateTime.UnixEpoch);
        script.ReplaceScenes(ToPreliminarySceneInputs(generated), DateTime.UnixEpoch);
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
        string? Narration, string? VisualDescription, int EstimatedDurationSeconds, string? Event,
        List<string?>? Present = null, string? Location = null);

    private sealed record GeneratedShot(string? Distance, string? Angle, string? Orientation);

    private sealed record GeneratedSceneElement(string? Subject, string? Text);

    private sealed record GeneratedSceneDesign(
        GeneratedShot? Shot, List<GeneratedSceneElement?>? Elements, string? Setting);
}