using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeScriptStore : IScriptStore
{
    private readonly List<Script> _scripts = new();
    private int _nextId = 1;

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public int Count => _scripts.Count;

    public Task<Script?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_scripts.FirstOrDefault(s => s.Id == id));

    public Task<IReadOnlyList<Script>> ListByIdeaAsync(int ideaId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Script>>(
            _scripts.Where(s => s.IdeaId == ideaId)
                .OrderByDescending(s => s.CreatedAtUtc)
                .ThenByDescending(s => s.Id)
                .ToList());

    public Task<Script?> FindBySourceJobAsync(int jobId, CancellationToken cancellationToken = default)
        => Task.FromResult(_scripts.FirstOrDefault(s => s.SourceJobId == jobId));

    public Task AddAsync(Script script, CancellationToken cancellationToken = default)
    {
        typeof(Script).GetProperty(nameof(Script.Id))!.SetValue(script, _nextId++);
        _scripts.Add(script);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Script script, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}