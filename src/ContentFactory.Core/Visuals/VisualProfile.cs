namespace ContentFactory.Core.Visuals;

public class VisualProfile
{
    public const int NameMaxLength = 100;
    public const int DescriptorMaxLength = 300;
    public const int NegativePromptMaxLength = 1000;

    // Richiesto da EF Core.
    private VisualProfile()
    {
    }

    public VisualProfile(
        string name, string style, string technique, string palette, string lighting,
        string negativePrompt, DateTime nowUtc)
    {
        Name = name;
        Style = style;
        Technique = technique;
        Palette = palette;
        Lighting = lighting;
        NegativePrompt = negativePrompt;
        IsActive = true;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Style { get; private set; } = string.Empty;
    public string Technique { get; private set; } = string.Empty;
    public string Palette { get; private set; } = string.Empty;
    public string Lighting { get; private set; } = string.Empty;

    /// <summary>Vuoto = si usa il negative prompt predefinito dell'applicazione.</summary>
    public string NegativePrompt { get; private set; } = string.Empty;

    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public void Update(
        string name, string style, string technique, string palette, string lighting,
        string negativePrompt, DateTime nowUtc)
    {
        Name = name;
        Style = style;
        Technique = technique;
        Palette = palette;
        Lighting = lighting;
        NegativePrompt = negativePrompt;
        UpdatedAtUtc = nowUtc;
    }

    public void SetActive(bool isActive, DateTime nowUtc)
    {
        IsActive = isActive;
        UpdatedAtUtc = nowUtc;
    }
}