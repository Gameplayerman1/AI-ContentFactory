using ContentFactory.Core.Ai;
using ContentFactory.Core.Images;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Ai;
using Microsoft.Extensions.Logging;

namespace ContentFactory.Infrastructure.Images;

/// <summary>Traduzioni inglesi delle descrizioni di uno script e indicazione se provengono dal file salvato.</summary>
public sealed record SceneTranslationOutcome(SceneTranslationFile File, bool Reused);

/// <summary>
/// Fornisce le descrizioni inglesi delle scene di uno script: riutilizza il file salvato se corrisponde alle descrizioni
/// originali correnti, altrimenti traduce <b>tutte</b> le scene con una sola chiamata, salva il file e, se previsto,
/// scarica il modello di testo dalla memoria prima che si usi la scheda video per le immagini.
/// Se la traduzione fallisce l'errore si propaga: non c'è mai un ripiego sul testo originale.
/// </summary>
public class SceneTranslationService
{
    private readonly SceneDescriptionTranslator _translator;
    private readonly SceneTranslationStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SceneTranslationService> _logger;
    private readonly IModelUnloader? _unloader;
    private readonly OllamaOptions? _ollamaOptions;

    public SceneTranslationService(
        SceneDescriptionTranslator translator,
        SceneTranslationStore store,
        TimeProvider timeProvider,
        ILogger<SceneTranslationService> logger,
        IModelUnloader? unloader = null,
        OllamaOptions? ollamaOptions = null)
    {
        _translator = translator;
        _store = store;
        _timeProvider = timeProvider;
        _logger = logger;
        _unloader = unloader;
        _ollamaOptions = ollamaOptions;
    }

    /// <exception cref="TextGenerationException">Traduzione non riuscita o non valida.</exception>
    /// <exception cref="ImageGenerationException">Le traduzioni non possono essere salvate.</exception>
    public async Task<SceneTranslationOutcome> GetAsync(Script script, CancellationToken cancellationToken = default)
    {
        var scenes = script.Scenes
            .Select(s => new SceneDescriptionInput(s.Order, s.VisualDescription))
            .ToList();

        var saved = await _store.ReadAsync(script.Id, cancellationToken);
        if (SceneTranslationFingerprint.IsReusable(saved, script.Id, scenes))
        {
            return new SceneTranslationOutcome(saved!, Reused: true);
        }

        var translation = await _translator.TranslateAsync(scenes, cancellationToken);

        var file = new SceneTranslationFile(
            SceneTranslationFile.CurrentVersion,
            SceneDescriptionTranslationPrompt.Version,
            script.Id,
            SceneTranslationFingerprint.Compute(scenes),
            _timeProvider.GetUtcNow().UtcDateTime,
            translation.Subjects,
            scenes
                .Select(s =>
                {
                    var translated = translation.Scenes.First(t => t.Order == s.Order);

                    return new SceneTranslationEntry(
                        s.Order,
                        SceneTranslationFingerprint.DescriptionHash(s.Description),
                        translated.Framing,
                        translated.Subjects,
                        translated.Groups,
                        translated.Objects,
                        translated.Interactions,
                        translated.Environment,
                        translated.Palette,
                        translated.Lighting,
                        translated.Avoid);
                })
                .ToList());

        await _store.SaveAsync(file, cancellationToken);
        await UnloadModelAsync(cancellationToken);

        return new SceneTranslationOutcome(file, Reused: false);
    }

    // Libera la memoria della scheda video prima di ComfyUI. Un errore qui non è bloccante: il modello
    // verrebbe comunque scaricato da Ollama dopo il tempo di inattività.
    private async Task UnloadModelAsync(CancellationToken cancellationToken)
    {
        if (_unloader is null || !(_ollamaOptions?.UnloadAfterImageTranslation ?? true))
        {
            return;
        }

        try
        {
            await _unloader.UnloadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Impossibile scaricare il modello di testo prima di generare le immagini.");
        }
    }
}
