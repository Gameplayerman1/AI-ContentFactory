using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Core.Pipeline;

public class JobService
{
    private readonly IJobStore _store;
    private readonly IIdeaStore _ideaStore;
    private readonly IScriptStore _scriptStore;
    private readonly TimeProvider _timeProvider;

    public JobService(
        IJobStore store, IIdeaStore ideaStore, IScriptStore scriptStore, TimeProvider timeProvider)
    {
        _store = store;
        _ideaStore = ideaStore;
        _scriptStore = scriptStore;
        _timeProvider = timeProvider;
    }

    public Task<PipelineJob?> GetAsync(int id, CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    public Task<IReadOnlyList<PipelineJob>> ListRecentAsync(
        int count = 50, CancellationToken cancellationToken = default)
        => _store.ListRecentAsync(count, cancellationToken);

    /// <summary>Accoda la generazione di uno script per un'idea approvata.</summary>
    /// <exception cref="KeyNotFoundException">Idea inesistente.</exception>
    /// <exception cref="JobValidationException">Idea non approvata o generazione già in corso per l'idea.</exception>
    public async Task<PipelineJob> EnqueueGenerateScriptAsync(
        int ideaId, CancellationToken cancellationToken = default)
    {
        var idea = await _ideaStore.GetByIdAsync(ideaId, cancellationToken)
                   ?? throw new KeyNotFoundException($"Idea {ideaId} non trovata.");

        if (idea.Status != IdeaStatus.Approved)
        {
            throw new JobValidationException(nameof(PipelineJob.TargetId), "L'idea deve essere approvata.");
        }

        if (await _store.HasActiveAsync(JobType.GenerateScript, ideaId, cancellationToken))
        {
            throw new JobValidationException(
                nameof(PipelineJob.TargetId), "Una generazione per questa idea è già in coda o in corso.");
        }

        var job = new PipelineJob(JobType.GenerateScript, ideaId, Now());
        await _store.AddAsync(job, cancellationToken);
        return job;
    }

    /// <summary>Accoda la generazione del video di uno script approvato e con almeno una scena.</summary>
    /// <exception cref="KeyNotFoundException">Script inesistente.</exception>
    /// <exception cref="JobValidationException">Script non approvato o senza scene, oppure video già in coda o in corso.</exception>
    public async Task<PipelineJob> EnqueueRenderVideoAsync(
        int scriptId, CancellationToken cancellationToken = default)
    {
        var script = await _scriptStore.GetByIdAsync(scriptId, cancellationToken)
                     ?? throw new KeyNotFoundException($"Script {scriptId} non trovato.");

        if (script.Status != ScriptStatus.Approved)
        {
            throw new JobValidationException(nameof(PipelineJob.TargetId), "Lo script deve essere approvato.");
        }

        if (script.Scenes.Count == 0)
        {
            throw new JobValidationException(nameof(PipelineJob.TargetId), "Lo script non ha scene.");
        }

        if (await _store.HasActiveAsync(JobType.RenderVideo, scriptId, cancellationToken))
        {
            throw new JobValidationException(
                nameof(PipelineJob.TargetId), "Un video per questo script è già in coda o in corso.");
        }

        var job = new PipelineJob(JobType.RenderVideo, scriptId, Now());
        await _store.AddAsync(job, cancellationToken);
        return job;
    }

    /// <summary>Accoda la generazione delle immagini (una per scena) di uno script approvato e con almeno una scena.</summary>
    /// <exception cref="KeyNotFoundException">Script inesistente.</exception>
    /// <exception cref="JobValidationException">Script non approvato o senza scene, oppure generazione già in coda o in corso.</exception>
    public async Task<PipelineJob> EnqueueGenerateImagesAsync(
        int scriptId, CancellationToken cancellationToken = default)
    {
        var script = await _scriptStore.GetByIdAsync(scriptId, cancellationToken)
                     ?? throw new KeyNotFoundException($"Script {scriptId} non trovato.");

        if (script.Status != ScriptStatus.Approved)
        {
            throw new JobValidationException(nameof(PipelineJob.TargetId), "Lo script deve essere approvato.");
        }

        if (script.Scenes.Count == 0)
        {
            throw new JobValidationException(nameof(PipelineJob.TargetId), "Lo script non ha scene.");
        }

        if (await _store.HasActiveAsync(JobType.GenerateImages, scriptId, cancellationToken))
        {
            throw new JobValidationException(
                nameof(PipelineJob.TargetId), "Le immagini per questo script sono già in coda o in generazione.");
        }

        var job = new PipelineJob(JobType.GenerateImages, scriptId, Now());
        await _store.AddAsync(job, cancellationToken);
        return job;
    }

    /// <summary>
    /// Preleva il prossimo job Pending e lo porta in Running (incrementando i tentativi). Null se la coda è vuota.
    /// Pensato per il solo runner.
    /// </summary>
    public async Task<PipelineJob?> TakeNextAsync(CancellationToken cancellationToken = default)
    {
        var job = await _store.TakeNextPendingAsync(cancellationToken);
        if (job is null)
        {
            return null;
        }

        job.MarkRunning(Now());
        await _store.UpdateAsync(job, cancellationToken);
        return job;
    }

    /// <exception cref="InvalidOperationException">Il job non è in Running.</exception>
    public async Task MarkSucceededAsync(PipelineJob job, int resultId, CancellationToken cancellationToken = default)
    {
        job.MarkSucceeded(resultId, Now());
        await _store.UpdateAsync(job, cancellationToken);
    }

    /// <exception cref="InvalidOperationException">Il job non è in Running.</exception>
    public async Task MarkFailedAsync(PipelineJob job, string error, CancellationToken cancellationToken = default)
    {
        job.MarkFailed(string.IsNullOrWhiteSpace(error) ? "Errore sconosciuto." : error, Now());
        await _store.UpdateAsync(job, cancellationToken);
    }

    /// <summary>Rimette in Pending i job rimasti Running dopo un'interruzione. Restituisce quanti ne ha recuperati.</summary>
    public async Task<int> RecoverInterruptedAsync(CancellationToken cancellationToken = default)
    {
        var running = await _store.ListRunningAsync(cancellationToken);

        foreach (var job in running)
        {
            job.ResetToPending();
            await _store.UpdateAsync(job, cancellationToken);
        }

        return running.Count;
    }

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;
}