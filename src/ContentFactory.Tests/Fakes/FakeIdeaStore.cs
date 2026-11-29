using ContentFactory.Core.Ideas;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeIdeaStore : IIdeaStore
{
    private readonly List<Idea> _ideas = new();
    private int _nextId = 1;

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public Task<Idea?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_ideas.FirstOrDefault(i => i.Id == id));

    public Task<IReadOnlyList<Idea>> ListByChannelAsync(
        int channelId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Idea>>(
            _ideas.Where(i => i.ChannelId == channelId)
                .OrderByDescending(i => i.CreatedAtUtc)
                .ThenByDescending(i => i.Id)
                .ToList());

    public Task AddAsync(Idea idea, CancellationToken cancellationToken = default)
    {
        typeof(Idea).GetProperty(nameof(Idea.Id))!.SetValue(idea, _nextId++);
        _ideas.Add(idea);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Idea idea, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}