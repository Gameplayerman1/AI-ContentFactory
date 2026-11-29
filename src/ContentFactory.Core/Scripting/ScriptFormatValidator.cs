using ContentFactory.Core.Formats;

namespace ContentFactory.Core.Scripting;

/// <summary>
/// Verifica che uno script rispetti un formato di generazione. Funzione pura: segnala tutti i problemi, non modifica nulla.
/// HookTargetSeconds è solo indicativo e non viene verificato.
/// </summary>
public static class ScriptFormatValidator
{
    public static ScriptFormatValidationResult Validate(Script script, GenerationFormat format)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(format);

        var issues = new List<ScriptFormatIssue>();
        var scenes = script.Scenes;

        if (scenes.Count > Script.MaxScenes)
        {
            issues.Add(new("Scenes",
                $"Lo script ha {scenes.Count} scene: il limite assoluto è {Script.MaxScenes}."));
        }
        else if (scenes.Count < format.MinScenes || scenes.Count > format.MaxScenes)
        {
            issues.Add(new("Scenes",
                $"Il numero di scene è {scenes.Count}, ma deve essere da {format.MinScenes} a {format.MaxScenes}."));
        }

        long total = 0;

        for (var i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i];
            var prefix = $"Scenes[{i}].";
            var label = $"Scena {i + 1}";
            var seconds = scene.EstimatedDurationSeconds;
            total += seconds;

            if (string.IsNullOrWhiteSpace(scene.Narration))
            {
                issues.Add(new(prefix + nameof(Scene.Narration), $"{label}: la narrazione è vuota."));
            }

            if (string.IsNullOrWhiteSpace(scene.VisualDescription))
            {
                issues.Add(new(prefix + nameof(Scene.VisualDescription), $"{label}: la descrizione visiva è vuota."));
            }

            if (seconds < Scene.MinDurationSeconds || seconds > Scene.MaxDurationSeconds)
            {
                issues.Add(new(prefix + nameof(Scene.EstimatedDurationSeconds),
                    $"{label}: la durata di {seconds} secondi è fuori dal limite assoluto " +
                    $"({Scene.MinDurationSeconds}-{Scene.MaxDurationSeconds} secondi)."));
            }
            else if (seconds < format.MinSceneSeconds || seconds > format.MaxSceneSeconds)
            {
                issues.Add(new(prefix + nameof(Scene.EstimatedDurationSeconds),
                    $"{label}: la durata di {seconds} secondi deve essere da {format.MinSceneSeconds} a {format.MaxSceneSeconds} secondi."));
            }
        }

        if (total > format.MaxTotalSeconds)
        {
            issues.Add(new("Scenes",
                $"La durata totale è {total} secondi, ma non deve superare {format.MaxTotalSeconds} secondi."));
        }

        return new ScriptFormatValidationResult(issues);
    }
}