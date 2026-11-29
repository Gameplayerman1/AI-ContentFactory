namespace ContentFactory.Core.Channels;

public class Channel
{
    public const int NameMaxLength = 100;
    public const int NicheMaxLength = 100;
    public const int ToneMaxLength = 1000;
    public const int LanguageMaxLength = 10;
    public const int AudienceMaxLength = 500;
    public const int GuidelinesMaxLength = 2000;
    public const int AvoidTopicsMaxLength = 1000;

    // Richiesto da EF Core.
    private Channel()
    {
    }

    public Channel(
        string name, ChannelPlatform platform, string niche, string tone, string language, DateTime nowUtc)
    {
        Name = name;
        Platform = platform;
        Niche = niche;
        Tone = tone;
        Language = language;
        IsActive = true;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;

    /// <summary>Immutabile dopo la creazione.</summary>
    public ChannelPlatform Platform { get; private set; }

    public string Niche { get; private set; } = string.Empty;
    public string Tone { get; private set; } = string.Empty;
    public string Language { get; private set; } = string.Empty;

    /// <summary>Pubblico di riferimento (facoltativo).</summary>
    public string Audience { get; private set; } = string.Empty;

    /// <summary>Linee guida editoriali (facoltative).</summary>
    public string Guidelines { get; private set; } = string.Empty;

    /// <summary>Argomenti da evitare (facoltativi).</summary>
    public string AvoidTopics { get; private set; } = string.Empty;

    /// <summary>
    /// Riferimento logico al formato predefinito del canale (senza vincolo in questo livello).
    /// Null = nessun formato configurato; 0 è riservato al formato di sistema e non viene mai memorizzato.
    /// </summary>
    public int? DefaultFormatId { get; private set; }

    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public void Update(string name, string niche, string tone, string language, DateTime nowUtc)
    {
        Name = name;
        Niche = niche;
        Tone = tone;
        Language = language;
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>Aggiorna il contesto editoriale. Presuppone input già validato.</summary>
    public void SetEditorialContext(
        string audience, string guidelines, string avoidTopics, int? defaultFormatId, DateTime nowUtc)
    {
        Audience = audience;
        Guidelines = guidelines;
        AvoidTopics = avoidTopics;
        DefaultFormatId = defaultFormatId;
        UpdatedAtUtc = nowUtc;
    }

    public void SetActive(bool isActive, DateTime nowUtc)
    {
        IsActive = isActive;
        UpdatedAtUtc = nowUtc;
    }
}