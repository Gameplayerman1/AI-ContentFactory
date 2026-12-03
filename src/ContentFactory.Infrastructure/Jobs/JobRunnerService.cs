using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;
using ContentFactory.Core.Images;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Infrastructure.Video;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ContentFactory.Infrastructure.Jobs;

/// <summary>Esegue i job in background, uno alla volta. Contiene solo orchestrazione, nessuna logica di dominio.</summary>
public class JobRunnerService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<JobRunnerService> _logger;

    public JobRunnerService(IServiceScopeFactory scopeFactory, ILogger<JobRunnerService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Non bloccare l'avvio dell'applicazione.
        await Task.Yield();

        var recovered = false;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var processed = false;

                try
                {
                    if (!recovered)
                    {
                        await RecoverAsync(stoppingToken);
                        recovered = true;
                    }

                    processed = await ProcessNextAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Errore nel ciclo del runner dei job.");
                }

                if (!processed)
                {
                    await Task.Delay(PollInterval, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Arresto dell'applicazione.
        }
    }

    /// <summary>Rimette in Pending i job rimasti Running dopo un'interruzione. Restituisce quanti ne ha recuperati.</summary>
    public async Task<int> RecoverAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var jobs = scope.ServiceProvider.GetRequiredService<JobService>();

        var count = await jobs.RecoverInterruptedAsync(cancellationToken);
        if (count > 0)
        {
            _logger.LogWarning("Recuperati {Count} job rimasti in esecuzione dopo l'interruzione.", count);
        }

        return count;
    }

    /// <summary>Esegue il prossimo job in coda. Restituisce false se la coda è vuota.</summary>
    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        var jobs = services.GetRequiredService<JobService>();

        var job = await jobs.TakeNextAsync(cancellationToken);
        if (job is null)
        {
            return false;
        }

        _logger.LogInformation("Job {JobId} avviato (tipo {Type}, target {TargetId}).", job.Id, job.Type, job.TargetId);

        try
        {
            var resultId = job.Type switch
            {
                JobType.GenerateScript => await GenerateScriptAsync(services, job, cancellationToken),
                JobType.RenderVideo => await RenderVideoAsync(services, job, cancellationToken),
                JobType.GenerateImages => await GenerateImagesAsync(services, job, cancellationToken),
                _ => throw new InvalidOperationException($"Tipo di job non supportato: {job.Type}.")
            };

            await jobs.MarkSucceededAsync(job, resultId, CancellationToken.None);
            _logger.LogInformation("Job {JobId} completato (risultato {ResultId}).", job.Id, resultId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Arresto dell'applicazione: il job resta Running e verrà recuperato al riavvio.
            _logger.LogInformation("Job {JobId} interrotto dall'arresto dell'applicazione.", job.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Job {JobId} fallito.", job.Id);
            await FailAsync(job.Id, Describe(ex));
        }

        return true;
    }

    private async Task<int> GenerateScriptAsync(IServiceProvider services, PipelineJob job, CancellationToken ct)
    {
        // Protezione dai duplicati: se l'app si è interrotta dopo il salvataggio dello script
        // ma prima di Succeeded, lo script del job esiste già e non va rigenerato.
        var scripts = services.GetRequiredService<IScriptStore>();
        var existing = await scripts.FindBySourceJobAsync(job.Id, ct);

        if (existing is not null)
        {
            _logger.LogWarning("Job {JobId}: script {ScriptId} già presente, generazione saltata.", job.Id, existing.Id);
            return existing.Id;
        }

        var generation = services.GetRequiredService<ScriptGenerationService>();
        var script = await generation.GenerateAsync(job.TargetId, ct, job.Id);
        return script.Id;
    }

    // Per RenderVideo il risultato registrato è l'id dello script; il file è video-{jobId}.mp4.
    private async Task<int> RenderVideoAsync(IServiceProvider services, PipelineJob job, CancellationToken ct)
    {
        var options = services.GetRequiredService<VideoOptions>();
        var outputPath = options.OutputPathFor(job.Id);

        // Il file compare solo a render completato: se esiste, il video è già pronto.
        if (File.Exists(outputPath))
        {
            _logger.LogWarning("Job {JobId}: video già presente, render saltato.", job.Id);
            return job.TargetId;
        }

        var scripts = services.GetRequiredService<IScriptStore>();
        var script = await scripts.GetByIdAsync(job.TargetId, ct)
                     ?? throw new KeyNotFoundException($"Script {job.TargetId} non trovato.");

        if (script.Status != ScriptStatus.Approved)
        {
            throw new VideoRenderException("Lo script non è più approvato.");
        }

        var renderer = services.GetRequiredService<IVideoRenderer>();
        await renderer.RenderAsync(script, outputPath, ct);
        return script.Id;
    }

    // Per GenerateImages il risultato registrato è l'id dello script; le immagini sono in script-{id}/scene-{n}.png.
    // Le immagini PNG già valide vengono saltate dal generatore, quindi un job ripreso riparte dalla scena mancante.
    private async Task<int> GenerateImagesAsync(IServiceProvider services, PipelineJob job, CancellationToken ct)
    {
        var scripts = services.GetRequiredService<IScriptStore>();
        var script = await scripts.GetByIdAsync(job.TargetId, ct)
                     ?? throw new KeyNotFoundException($"Script {job.TargetId} non trovato.");

        if (script.Status != ScriptStatus.Approved)
        {
            throw new ImageGenerationException("Lo script non è più approvato.");
        }

        var options = services.GetRequiredService<ComfyUiOptions>();
        var generator = services.GetRequiredService<IImageGenerator>();
        var metadata = services.GetRequiredService<SceneImageMetadataStore>();

        // Si generano solo le immagini mancanti: un PNG completo non si tocca (né l'immagine né i suoi metadati).
        var pending = script.Scenes
            .Where(s => !ComfyUiImageGenerator.IsCompletePng(options.OutputPathFor(script.Id, s.Order)))
            .ToList();

        if (pending.Count == 0)
        {
            _logger.LogInformation("Job {JobId}: nessuna immagine mancante.", job.Id);
            return script.Id;
        }

        // Descrizioni inglesi per SDXL: una sola chiamata per tutte le scene dello script (anche se ne servono
        // poche, per tenere uniforme la descrizione dei personaggi), riutilizzata finché le descrizioni originali
        // non cambiano. Se la traduzione fallisce il job fallisce: nessun ripiego sul testo originale.
        var translations = await services.GetRequiredService<SceneTranslationService>().GetAsync(script, ct);
        _logger.LogInformation(
            translations.Reused
                ? "Job {JobId}: traduzioni delle descrizioni riutilizzate."
                : "Job {JobId}: descrizioni delle scene tradotte in inglese.",
            job.Id);

        foreach (var scene in script.Scenes)
        {
            ct.ThrowIfCancellationRequested();

            var imagePath = options.OutputPathFor(script.Id, scene.Order);

            if (ComfyUiImageGenerator.IsCompletePng(imagePath))
            {
                _logger.LogInformation(
                    "Job {JobId}: immagine scena {Order}/{Total} già presente, non modificata.",
                    job.Id, scene.Order, script.Scenes.Count);
                continue;
            }

            var content = translations.File.ImageContentFor(scene.Order)
                          ?? throw new ImageGenerationException(
                              $"Traduzione mancante per la scena {scene.Order}.");

            // Prompt composto dai campi strutturati della scena (composizione, soggetti con azione, ambiente, colori,
            // luce, esclusioni) e dallo snapshot del profilo visivo dello script (stile e tecnica; palette e luce
            // solo come predefiniti).
            var prompt = ImagePromptBuilder.Build(
                content, script.Visual, options.StylePromptSuffix, options.NegativePrompt);

            if (prompt.EstimatedSceneTokens > ImagePromptBuilder.SceneTokenBudget)
            {
                _logger.LogWarning(
                    "Job {JobId}: la scena {Order} supera il budget indicativo di token (stimati {Tokens}, budget {Budget}); nessun contenuto è stato scartato.",
                    job.Id, scene.Order, prompt.EstimatedSceneTokens, ImagePromptBuilder.SceneTokenBudget);
            }

            var seed = (long)script.Id * 1000 + scene.Order;
            await generator.GenerateAsync(prompt.Positive, prompt.Negative, seed, imagePath, ct);

            // I metadati si scrivono dopo il PNG: descrivono l'immagine appena generata. L'impronta usa la
            // descrizione originale; quella inglese è registrata per audit.
            await metadata.SaveAsync(
                script.Id, scene.Order, scene.VisualDescription, script.Visual, prompt, seed, attempt: 0,
                englishDescription: prompt.SceneText, estimatedTokens: prompt.EstimatedTokens,
                estimatedSceneTokens: prompt.EstimatedSceneTokens, cancellationToken: ct);

            _logger.LogInformation(
                "Job {JobId}: immagine scena {Order}/{Total} pronta.", job.Id, scene.Order, script.Scenes.Count);
        }

        return script.Id;
    }

    // Scope nuovo: il DbContext dello scope del job può contenere entità non salvabili.
    private async Task FailAsync(int jobId, string error)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var jobs = scope.ServiceProvider.GetRequiredService<JobService>();

            var job = await jobs.GetAsync(jobId, CancellationToken.None);
            if (job is { Status: JobStatus.Running })
            {
                await jobs.MarkFailedAsync(job, error, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Impossibile registrare il fallimento del job {JobId}.", jobId);
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        TextGenerationException => ex.Message,
        VideoRenderException => ex.Message,
        ScriptValidationException { Field: nameof(Channel.DefaultFormatId) } fv
            => $"Formato di generazione non utilizzabile: {fv.Message}",
        ScriptValidationException sv => $"Script generato non valido ({sv.Field}): {sv.Message}",
        KeyNotFoundException => ex.Message,
        ImageGenerationException => ex.Message,
        _ => $"Errore imprevisto: {ex.Message}"
    };
}