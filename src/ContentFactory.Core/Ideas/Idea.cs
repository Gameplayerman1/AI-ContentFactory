namespace ContentFactory.Core.Ideas;

public class Idea
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    // Richiesto da EF Core.
    private Idea()
    {
    }

    public Idea(int channelId, string title, string description, DateTime nowUtc)
    {
        ChannelId = channelId;
        Title = title;
        Description = description;
        Status = IdeaStatus.New;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public int Id { get; private set; }

    /// <summary>Immutabile dopo la creazione.</summary>
    public int ChannelId { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public IdeaStatus Status { get; private set; } = IdeaStatus.New;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public void Update(string title, string description, DateTime nowUtc)
    {
        Title = title;
        Description = description;
        UpdatedAtUtc = nowUtc;
    }

    public void SetStatus(IdeaStatus status, DateTime nowUtc)
    {
        Status = status;
        UpdatedAtUtc = nowUtc;
    }
}