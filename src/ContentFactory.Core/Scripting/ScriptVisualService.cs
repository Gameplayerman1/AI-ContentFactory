using ContentFactory.Core.Visuals;

namespace ContentFactory.Core.Scripting;

public class ScriptVisualService
{
    private readonly IScriptStore _scriptStore;
    private readonly IVisualProfileStore _profileStore;
    private readonly TimeProvider _timeProvider;

    public ScriptVisualService(
        IScriptStore scriptStore, IVisualProfileStore profileStore, TimeProvider timeProvider)
    {
        _scriptStore = scriptStore;
        _profileStore = profileStore;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Associa allo script il profilo indicato copiandone lo snapshot (anche se già associato: lo snapshot viene rifatto),
    /// oppure, con <c>null</c>, rimuove profilo e snapshot.
    /// </summary>
    /// <exception cref="KeyNotFoundException">Script o profilo inesistente.</exception>
    /// <exception cref="ScriptValidationException">Script approvato o profilo disattivato.</exception>
    public async Task<Script> SetVisualProfileAsync(
        int scriptId, int? visualProfileId, CancellationToken cancellationToken = default)
    {
        var script = await _scriptStore.GetByIdAsync(scriptId, cancellationToken)
                     ?? throw new KeyNotFoundException($"Script {scriptId} non trovato.");

        if (script.Status == ScriptStatus.Approved)
        {
            throw new ScriptValidationException(
                nameof(Script.Status), "Uno script approvato non può essere modificato: riportalo prima in bozza.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (visualProfileId is null)
        {
            // Già senza profilo: nessuna modifica, nessun salvataggio.
            if (script.VisualProfileId is null && script.Visual is null)
            {
                return script;
            }

            script.ClearVisual(now);
        }
        else
        {
            var profile = await _profileStore.GetByIdAsync(visualProfileId.Value, cancellationToken)
                          ?? throw new KeyNotFoundException($"Profilo visivo {visualProfileId} non trovato.");

            if (!profile.IsActive)
            {
                throw new ScriptValidationException(
                    nameof(Script.VisualProfileId), "Il profilo visivo è disattivato.");
            }

            script.SetVisual(profile.Id, VisualSnapshot.From(profile), now);
        }

        await _scriptStore.UpdateAsync(script, cancellationToken);
        return script;
    }
}