using ContentFactory.Core.Visuals;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class VisualProfileStore : IVisualProfileStore
{
    // SQLITE_CONSTRAINT (19) con estensione SQLITE_CONSTRAINT_UNIQUE (2067).
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintUnique = 2067;

    // SQLite segnala la violazione come "UNIQUE constraint failed: VisualProfiles.Name".
    private const string NameColumn = "VisualProfiles.Name";

    private readonly ContentDbContext _db;

    public VisualProfileStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<VisualProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => _db.VisualProfiles.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<VisualProfile>> ListAsync(CancellationToken cancellationToken = default)
        => await _db.VisualProfiles
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);

    public Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default)
        => _db.VisualProfiles.AnyAsync(
            p => p.Name == name && (excludeId == null || p.Id != excludeId),
            cancellationToken);

    public async Task AddAsync(VisualProfile profile, CancellationToken cancellationToken = default)
    {
        _db.VisualProfiles.Add(profile);
        await SaveAsync(profile, cancellationToken);
    }

    /// <remarks>
    /// Presuppone che <paramref name="profile"/> sia già tracciato dal DbContext
    /// (caricato tramite <see cref="GetByIdAsync"/>): vengono salvate le sole modifiche rilevate.
    /// </remarks>
    public Task UpdateAsync(VisualProfile profile, CancellationToken cancellationToken = default)
        => SaveAsync(profile, cancellationToken);

    private async Task SaveAsync(VisualProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsNameUniqueViolation(ex))
        {
            // Evita di lasciare nel contesto un'entità non salvabile.
            _db.Entry(profile).State = EntityState.Detached;
            throw VisualProfileValidationException.DuplicateName();
        }
    }

    private static bool IsNameUniqueViolation(DbUpdateException ex)
        => ex.InnerException is SqliteException
        {
            SqliteErrorCode: SqliteConstraint,
            SqliteExtendedErrorCode: SqliteConstraintUnique
        } sqliteEx
        && sqliteEx.Message.Contains(NameColumn, StringComparison.Ordinal);
}