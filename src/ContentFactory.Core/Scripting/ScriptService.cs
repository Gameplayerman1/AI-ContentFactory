using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

public class ScriptService
{
    private readonly IScriptStore _store;
    private readonly IIdeaStore _ideaStore;
    private readonly TimeProvider _timeProvider;

    public ScriptService(IScriptStore store, IIdeaStore ideaStore, TimeProvider timeProvider)
    {
        _store = store;
        _ideaStore = ideaStore;
        _timeProvider = timeProvider;
    }

    public Task<Script?> GetAsync(int id, CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    /// <exception cref="KeyNotFoundException">Idea inesistente.</exception>
    public async Task<IReadOnlyList<Script>> ListByIdeaAsync(
        int ideaId, CancellationToken cancellationToken = default)
    {
        await GetExistingIdeaAsync(ideaId, cancellationToken);
        return await _store.ListByIdeaAsync(ideaId, cancellationToken);
    }

    /// <param name="scenes">Scene iniziali opzionali (null = nessuna scena); se presenti vengono salvate insieme allo script.</param>
    /// <param name="sourceJobId">Job che ha generato lo script, se presente.</param>
    /// <exception cref="ScriptValidationException">Dati non validi o idea non approvata.</exception>
    /// <exception cref="KeyNotFoundException">Idea inesistente.</exception>
    public async Task<Script> CreateAsync(
        int ideaId, string? title, string? hook, IReadOnlyList<SceneInput>? scenes = null,
        int? sourceJobId = null, CancellationToken cancellationToken = default)
    {
        var (t, h) = ValidateHeader(title, hook);
        var validScenes = scenes is null ? null : ValidateScenes(scenes);

        var idea = await GetExistingIdeaAsync(ideaId, cancellationToken);
        if (idea.Status != IdeaStatus.Approved)
        {
            throw new ScriptValidationException(nameof(Script.IdeaId), "L'idea deve essere approvata.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var script = new Script(ideaId, t, h, now, sourceJobId);
        if (validScenes is not null)
        {
            script.ReplaceScenes(validScenes, now);
        }

        await _store.AddAsync(script, cancellationToken);
        return script;
    }

    /// <exception cref="ScriptValidationException">Dati non validi o script approvato.</exception>
    /// <exception cref="KeyNotFoundException">Script inesistente.</exception>
    public async Task<Script> UpdateAsync(
        int id, string? title, string? hook, CancellationToken cancellationToken = default)
    {
        var script = await GetExistingAsync(id, cancellationToken);
        EnsureEditable(script);
        var (t, h) = ValidateHeader(title, hook);

        script.Update(t, h, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(script, cancellationToken);
        return script;
    }

    /// <summary>Sostituisce l'intero elenco di scene (1-30), numerandole da 1.</summary>
    /// <exception cref="ScriptValidationException">Scene non valide o script approvato.</exception>
    /// <exception cref="KeyNotFoundException">Script inesistente.</exception>
    public async Task<Script> ReplaceScenesAsync(
        int id, IReadOnlyList<SceneInput>? scenes, CancellationToken cancellationToken = default)
    {
        var script = await GetExistingAsync(id, cancellationToken);
        EnsureEditable(script);
        var validScenes = ValidateScenes(scenes);

        script.ReplaceScenes(validScenes, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(script, cancellationToken);
        return script;
    }

    /// <exception cref="ScriptValidationException">Stato non valido o approvazione senza scene.</exception>
    /// <exception cref="KeyNotFoundException">Script inesistente.</exception>
    public async Task<Script> SetStatusAsync(
        int id, ScriptStatus status, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ScriptValidationException(nameof(Script.Status), "Lo stato non è valido.");
        }

        var script = await GetExistingAsync(id, cancellationToken);

        // Stato invariato: nessuna modifica, nessun salvataggio.
        if (script.Status == status)
        {
            return script;
        }

        if (status == ScriptStatus.Approved && script.Scenes.Count == 0)
        {
            throw new ScriptValidationException(
                nameof(Script.Status), "Uno script senza scene non può essere approvato.");
        }

        script.SetStatus(status, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(script, cancellationToken);
        return script;
    }

    private static void EnsureEditable(Script script)
    {
        if (script.Status == ScriptStatus.Approved)
        {
            throw new ScriptValidationException(
                nameof(Script.Status), "Uno script approvato non può essere modificato: riportalo prima in bozza.");
        }
    }

    private async Task<Script> GetExistingAsync(int id, CancellationToken cancellationToken)
        => await _store.GetByIdAsync(id, cancellationToken)
           ?? throw new KeyNotFoundException($"Script {id} non trovato.");

    private async Task<Idea> GetExistingIdeaAsync(int ideaId, CancellationToken cancellationToken)
        => await _ideaStore.GetByIdAsync(ideaId, cancellationToken)
           ?? throw new KeyNotFoundException($"Idea {ideaId} non trovata.");

    private static (string Title, string Hook) ValidateHeader(string? title, string? hook)
    {
        return (
            Required(title, nameof(Script.Title), "Il titolo", Script.TitleMaxLength),
            Optional(hook, nameof(Script.Hook), "L'hook", Script.HookMaxLength));
    }

    private static List<SceneInput> ValidateScenes(IReadOnlyList<SceneInput>? scenes)
    {
        if (scenes is null || scenes.Count == 0)
        {
            throw new ScriptValidationException("Scenes", "Serve almeno una scena.");
        }

        if (scenes.Count > Script.MaxScenes)
        {
            throw new ScriptValidationException("Scenes", $"Lo script non può avere più di {Script.MaxScenes} scene.");
        }

        var result = new List<SceneInput>(scenes.Count);

        for (var i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i];
            var prefix = $"Scenes[{i}].";

            var narration = Required(
                scene.Narration, prefix + nameof(Scene.Narration), "La narrazione", Scene.NarrationMaxLength);
            var visual = Required(
                scene.VisualDescription, prefix + nameof(Scene.VisualDescription),
                "La descrizione visiva", Scene.VisualDescriptionMaxLength);

            if (scene.EstimatedDurationSeconds is < Scene.MinDurationSeconds or > Scene.MaxDurationSeconds)
            {
                throw new ScriptValidationException(
                    prefix + nameof(Scene.EstimatedDurationSeconds),
                    $"La durata deve essere tra {Scene.MinDurationSeconds} e {Scene.MaxDurationSeconds} secondi.");
            }

            result.Add(new SceneInput(narration, visual, scene.EstimatedDurationSeconds));
        }

        return result;
    }

    private static string Required(string? value, string field, string label, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ScriptValidationException(field, $"{label} è obbligatorio.");
        }

        return CheckLength(trimmed, field, label, maxLength);
    }

    private static string Optional(string? value, string field, string label, int maxLength)
        => CheckLength(value?.Trim() ?? string.Empty, field, label, maxLength);

    private static string CheckLength(string value, string field, string label, int maxLength)
    {
        if (value.Length > maxLength)
        {
            throw new ScriptValidationException(field, $"{label} non può superare {maxLength} caratteri.");
        }

        return value;
    }
}