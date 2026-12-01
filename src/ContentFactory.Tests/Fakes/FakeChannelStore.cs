using ContentFactory.Core.Channels;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeChannelStore : IChannelStore
{
    private readonly List<Channel> _channels = new();
    private int _nextId = 1;

    /// <summary>Numero di chiamate a <see cref="AddAsync"/>.</summary>
    public int AddCalls { get; private set; }

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public int Count => _channels.Count;

    /// <summary>Crea e registra un canale di test.</summary>
    public Channel AddChannel(
        string name = "Canale", ChannelPlatform platform = ChannelPlatform.YouTube, bool isActive = true)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var channel = new Channel(name, platform, "Tech", string.Empty, "it", now);
        if (!isActive)
        {
            channel.SetActive(false, now);
        }

        typeof(Channel).GetProperty(nameof(Channel.Id))!.SetValue(channel, _nextId++);
        _channels.Add(channel);
        return channel;
    }

    public Task<Channel?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_channels.FirstOrDefault(c => c.Id == id));

    public Task<IReadOnlyList<Channel>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Channel>>(_channels.ToList());

    public Task<bool> NameExistsAsync(
        ChannelPlatform platform, string name, int? excludeId, CancellationToken cancellationToken = default)
        => Task.FromResult(_channels.Any(c =>
            c.Platform == platform
            && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)
            && (excludeId == null || c.Id != excludeId)));

    public Task AddAsync(Channel channel, CancellationToken cancellationToken = default)
    {
        AddCalls++;
        typeof(Channel).GetProperty(nameof(Channel.Id))!.SetValue(channel, _nextId++);
        _channels.Add(channel);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Channel channel, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}