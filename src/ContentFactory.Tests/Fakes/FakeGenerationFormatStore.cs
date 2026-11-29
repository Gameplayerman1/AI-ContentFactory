using ContentFactory.Core.Formats;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeGenerationFormatStore : IGenerationFormatStore
{
    private readonly List<GenerationFormat> _formats = new();
    private int _nextId = 1;

    public int Count => _formats.Count;

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public Task<GenerationFormat?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_formats.FirstOrDefault(f => f.Id == id));

    public Task<IReadOnlyList<GenerationFormat>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<GenerationFormat>>(
            _formats.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList());

    public Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default)
        => Task.FromResult(_formats.Any(f =>
            string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)
            && (excludeId == null || f.Id != excludeId)));

    public Task AddAsync(GenerationFormat format, CancellationToken cancellationToken = default)
    {
        typeof(GenerationFormat).GetProperty(nameof(GenerationFormat.Id))!.SetValue(format, _nextId++);
        _formats.Add(format);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(GenerationFormat format, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}