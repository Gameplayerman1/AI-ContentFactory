namespace ContentFactory.Core.Scripting;

public class Scene
{
    public const int NarrationMaxLength = 2000;
    public const int VisualDescriptionMaxLength = 2000;
    public const int MinDurationSeconds = 1;
    public const int MaxDurationSeconds = 120;

    // Richiesto da EF Core.
    private Scene()
    {
    }

    // Le scene si creano solo tramite Script.ReplaceScenes.
    internal Scene(int order, string narration, string visualDescription, int estimatedDurationSeconds)
    {
        Order = order;
        Narration = narration;
        VisualDescription = visualDescription;
        EstimatedDurationSeconds = estimatedDurationSeconds;
    }

    public int Id { get; private set; }
    public int ScriptId { get; private set; }

    /// <summary>Posizione nello script, da 1.</summary>
    public int Order { get; private set; }

    public string Narration { get; private set; } = string.Empty;
    public string VisualDescription { get; private set; } = string.Empty;
    public int EstimatedDurationSeconds { get; private set; }
}