using ContentFactory.Core.Visuals;

namespace ContentFactory.Core.Scripting;

public class Script
{
    public const int TitleMaxLength = 200;
    public const int HookMaxLength = 500;
    public const int MaxScenes = 30;

    private readonly List<Scene> _scenes = new();

    // Richiesto da EF Core.
    private Script()
    {
    }

    public Script(int ideaId, string title, string hook, DateTime nowUtc, int? sourceJobId = null)
    {
        IdeaId = ideaId;
        Title = title;
        Hook = hook;
        SourceJobId = sourceJobId;
        Status = ScriptStatus.Draft;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public int Id { get; private set; }

    /// <summary>Immutabile dopo la creazione.</summary>
    public int IdeaId { get; private set; }

    /// <summary>Job che ha generato lo script (null per gli script manuali). Immutabile.</summary>
    public int? SourceJobId { get; private set; }
    
    /// <summary>Profilo visivo di origine (solo informativo, senza vincolo): lo snapshot è autosufficiente.</summary>
    public int? VisualProfileId { get; private set; }

    /// <summary>Copia delle impostazioni visive al momento della scelta; null se nessun profilo.</summary>
    public VisualSnapshot? Visual { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Hook { get; private set; } = string.Empty;
    public ScriptStatus Status { get; private set; } = ScriptStatus.Draft;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    /// <summary>Ordinate per <see cref="Scene.Order"/> quando lo script è caricato con le scene.</summary>
    public IReadOnlyList<Scene> Scenes => _scenes;

    public void Update(string title, string hook, DateTime nowUtc)
    {
        Title = title;
        Hook = hook;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>Sostituisce tutte le scene e le numera da 1 nell'ordine ricevuto. Presuppone input già validato.</summary>
    public void ReplaceScenes(IReadOnlyList<SceneInput> scenes, DateTime nowUtc)
    {
        _scenes.Clear();

        for (var i = 0; i < scenes.Count; i++)
        {
            var s = scenes[i];
            _scenes.Add(new Scene(i + 1, s.Narration, s.VisualDescription, s.EstimatedDurationSeconds));
        }

        UpdatedAtUtc = nowUtc;
    }

    public void SetStatus(ScriptStatus status, DateTime nowUtc)
    {
        Status = status;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>Associa un profilo e ne salva lo snapshot, sostituendo quello precedente.</summary>
    public void SetVisual(int visualProfileId, VisualSnapshot snapshot, DateTime nowUtc)
    {
        VisualProfileId = visualProfileId;
        Visual = snapshot;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>Rimuove profilo e snapshot.</summary>
    public void ClearVisual(DateTime nowUtc)
    {
        VisualProfileId = null;
        Visual = null;
        UpdatedAtUtc = nowUtc;
    }

}