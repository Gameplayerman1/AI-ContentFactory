using ContentFactory.Core.Visuals;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeVisualProfileStore : IVisualProfileStore
{
    private readonly List<VisualProfile> _profiles = new();
    private int _nextId = 1;

    public int Count => _profiles.Count;

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public Task<VisualProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_profiles.FirstOrDefault(p => p.Id == id));

    public Task<IReadOnlyList<VisualProfile>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<VisualProfile>>(
            _profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList());

    public Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default)
        => Task.FromResult(_profiles.Any(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
            && (excludeId == null || p.Id != excludeId)));

    public Task AddAsync(VisualProfile profile, CancellationToken cancellationToken = default)
    {
        typeof(VisualProfile).GetProperty(nameof(VisualProfile.Id))!.SetValue(profile, _nextId++);
        _profiles.Add(profile);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(VisualProfile profile, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}