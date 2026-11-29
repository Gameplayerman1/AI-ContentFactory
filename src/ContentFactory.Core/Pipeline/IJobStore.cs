namespace ContentFactory.Core.Pipeline;

public interface IJobStore
{
    Task<PipelineJob?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>I job più recenti, per data di creazione decrescente, poi Id decrescente.</summary>
    Task<IReadOnlyList<PipelineJob>> ListRecentAsync(int count, CancellationToken cancellationToken = default);

    /// <summary>True se esiste un job Pending o Running dello stesso tipo sullo stesso target.</summary>
    Task<bool> HasActiveAsync(JobType type, int targetId, CancellationToken cancellationToken = default);

    /// <summary>Il job Pending più vecchio (data di creazione, poi Id), tracciato; null se non ce ne sono.</summary>
    Task<PipelineJob?> TakeNextPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>Job in stato Running, tracciati (per il recupero dopo un riavvio).</summary>
    Task<IReadOnlyList<PipelineJob>> ListRunningAsync(CancellationToken cancellationToken = default);

    Task AddAsync(PipelineJob job, CancellationToken cancellationToken = default);

    /// <remarks>Presuppone che il job sia già tracciato (restituito da <see cref="TakeNextPendingAsync"/>, <see cref="ListRunningAsync"/> o <see cref="GetByIdAsync"/>).</remarks>
    Task UpdateAsync(PipelineJob job, CancellationToken cancellationToken = default);
}