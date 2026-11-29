using ContentFactory.Core.Pipeline;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class JobStore : IJobStore
{
    // SQLITE_CONSTRAINT (19) con estensione SQLITE_CONSTRAINT_UNIQUE (2067).
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintUnique = 2067;

    // SQLite segnala la violazione come "UNIQUE constraint failed: PipelineJobs.Type, PipelineJobs.TargetId".
    private const string TypeColumn = "PipelineJobs.Type";
    private const string TargetColumn = "PipelineJobs.TargetId";

    private readonly ContentDbContext _db;

    public JobStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<PipelineJob?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => _db.PipelineJobs.FirstOrDefaultAsync(j => j.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PipelineJob>> ListRecentAsync(
        int count, CancellationToken cancellationToken = default)
        => await _db.PipelineJobs
            .AsNoTracking()
            .OrderByDescending(j => j.CreatedAtUtc)
            .ThenByDescending(j => j.Id)
            .Take(count)
            .ToListAsync(cancellationToken);

    public Task<bool> HasActiveAsync(JobType type, int targetId, CancellationToken cancellationToken = default)
        => _db.PipelineJobs.AnyAsync(
            j => j.Type == type
                 && j.TargetId == targetId
                 && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running),
            cancellationToken);

    public Task<PipelineJob?> TakeNextPendingAsync(CancellationToken cancellationToken = default)
        => _db.PipelineJobs
            .Where(j => j.Status == JobStatus.Pending)
            .OrderBy(j => j.CreatedAtUtc)
            .ThenBy(j => j.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PipelineJob>> ListRunningAsync(CancellationToken cancellationToken = default)
        => await _db.PipelineJobs
            .Where(j => j.Status == JobStatus.Running)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(PipelineJob job, CancellationToken cancellationToken = default)
    {
        _db.PipelineJobs.Add(job);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsActiveJobViolation(ex))
        {
            // Evita di lasciare nel contesto un'entità non salvabile.
            _db.Entry(job).State = EntityState.Detached;
            throw new JobValidationException(
                nameof(PipelineJob.TargetId), "Esiste già un job in coda o in corso per questo elemento.");
        }
    }

    /// <remarks>
    /// Presuppone che <paramref name="job"/> sia già tracciato dal DbContext
    /// (restituito da questo store): vengono salvate le sole modifiche rilevate.
    /// </remarks>
    public Task UpdateAsync(PipelineJob job, CancellationToken cancellationToken = default)
        => _db.SaveChangesAsync(cancellationToken);

    private static bool IsActiveJobViolation(DbUpdateException ex)
        => ex.InnerException is SqliteException
        {
            SqliteErrorCode: SqliteConstraint,
            SqliteExtendedErrorCode: SqliteConstraintUnique
        } sqliteEx
        && sqliteEx.Message.Contains(TypeColumn, StringComparison.Ordinal)
        && sqliteEx.Message.Contains(TargetColumn, StringComparison.Ordinal);
}