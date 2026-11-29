namespace ContentFactory.Core.Formats;

public class GenerationFormat
{
    public const int NameMaxLength = 100;
    public const int InstructionsMaxLength = 1000;

    // Richiesto da EF Core.
    private GenerationFormat()
    {
    }

    public GenerationFormat(
        string name, int minScenes, int maxScenes, int minSceneSeconds, int maxSceneSeconds,
        int maxTotalSeconds, int hookTargetSeconds, string instructions, DateTime nowUtc)
    {
        Name = name;
        MinScenes = minScenes;
        MaxScenes = maxScenes;
        MinSceneSeconds = minSceneSeconds;
        MaxSceneSeconds = maxSceneSeconds;
        MaxTotalSeconds = maxTotalSeconds;
        HookTargetSeconds = hookTargetSeconds;
        Instructions = instructions;
        IsActive = true;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>
    /// Formato di sistema, non persistito (Id 0): usato solo quando il canale non ha un formato configurato.
    /// Ogni accesso restituisce una nuova istanza indipendente, così una modifica accidentale non influenza gli altri usi.
    /// </summary>
    public static GenerationFormat Default => new(
        "Predefinito", 5, 8, 3, 10, 60, 3, string.Empty,
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int MinScenes { get; private set; }
    public int MaxScenes { get; private set; }
    public int MinSceneSeconds { get; private set; }
    public int MaxSceneSeconds { get; private set; }
    public int MaxTotalSeconds { get; private set; }

    /// <summary>
    /// Obiettivo indicativo per il modello (l'hook va letto in circa questo tempo). Non è un vincolo verificato;
    /// 0 = nessuna indicazione sull'hook.
    /// </summary>
    public int HookTargetSeconds { get; private set; }

    public string Instructions { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public void Update(
        string name, int minScenes, int maxScenes, int minSceneSeconds, int maxSceneSeconds,
        int maxTotalSeconds, int hookTargetSeconds, string instructions, DateTime nowUtc)
    {
        Name = name;
        MinScenes = minScenes;
        MaxScenes = maxScenes;
        MinSceneSeconds = minSceneSeconds;
        MaxSceneSeconds = maxSceneSeconds;
        MaxTotalSeconds = maxTotalSeconds;
        HookTargetSeconds = hookTargetSeconds;
        Instructions = instructions;
        UpdatedAtUtc = nowUtc;
    }

    public void SetActive(bool isActive, DateTime nowUtc)
    {
        IsActive = isActive;
        UpdatedAtUtc = nowUtc;
    }
}