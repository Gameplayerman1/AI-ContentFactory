using ContentFactory.Core.Pipeline;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeJobStore : IJobStore
{
    private readonly List<PipelineJob> _jobs = new();
    private int _nextId = 1;

    public int Count => _jobs.Count;

    /// <summary>Numero di chiamate a <see cref="UpdateAsync"/>.</summary>
    public int UpdateCalls { get; private set; }

    public Task<PipelineJob?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => Task.FromResult(_jobs.FirstOrDefault(j => j.Id == id));

    public Task<IReadOnlyList<PipelineJob>> ListRecentAsync(int count, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<PipelineJob>>(
            _jobs.OrderByDescending(j => j.CreatedAtUtc)
                .ThenByDescending(j => j.Id)
                .Take(count)
                .ToList());

    public Task<bool> HasActiveAsync(JobType type, int targetId, CancellationToken cancellationToken = default)
        => Task.FromResult(_jobs.Any(j =>
            j.Type == type
            && j.TargetId == targetId
            && j.Status is JobStatus.Pending or JobStatus.Running));

    public Task<PipelineJob?> TakeNextPendingAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_jobs
            .Where(j => j.Status == JobStatus.Pending)
            .OrderBy(j => j.CreatedAtUtc)
            .ThenBy(j => j.Id)
            .FirstOrDefault());

    public Task<IReadOnlyList<PipelineJob>> ListRunningAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<PipelineJob>>(
            _jobs.Where(j => j.Status == JobStatus.Running).ToList());

    public Task AddAsync(PipelineJob job, CancellationToken cancellationToken = default)
    {
        typeof(PipelineJob).GetProperty(nameof(PipelineJob.Id))!.SetValue(job, _nextId++);
        _jobs.Add(job);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(PipelineJob job, CancellationToken cancellationToken = default)
    {
        UpdateCalls++;
        return Task.CompletedTask;
    }
}