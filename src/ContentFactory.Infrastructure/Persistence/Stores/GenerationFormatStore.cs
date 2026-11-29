using ContentFactory.Core.Formats;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class GenerationFormatStore : IGenerationFormatStore
{
    // SQLITE_CONSTRAINT (19) con estensione SQLITE_CONSTRAINT_UNIQUE (2067).
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintUnique = 2067;

    // SQLite segnala la violazione come "UNIQUE constraint failed: GenerationFormats.Name".
    private const string NameColumn = "GenerationFormats.Name";

    private readonly ContentDbContext _db;

    public GenerationFormatStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<GenerationFormat?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => _db.GenerationFormats.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public async Task<IReadOnlyList<GenerationFormat>> ListAsync(CancellationToken cancellationToken = default)
        => await _db.GenerationFormats
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .ToListAsync(cancellationToken);

    public Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default)
        => _db.GenerationFormats.AnyAsync(
            f => f.Name == name && (excludeId == null || f.Id != excludeId),
            cancellationToken);

    public async Task AddAsync(GenerationFormat format, CancellationToken cancellationToken = default)
    {
        _db.GenerationFormats.Add(format);
        await SaveAsync(format, cancellationToken);
    }

    /// <remarks>
    /// Presuppone che <paramref name="format"/> sia già tracciato dal DbContext
    /// (caricato tramite <see cref="GetByIdAsync"/>): vengono salvate le sole modifiche rilevate.
    /// </remarks>
    public Task UpdateAsync(GenerationFormat format, CancellationToken cancellationToken = default)
        => SaveAsync(format, cancellationToken);

    private async Task SaveAsync(GenerationFormat format, CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsNameUniqueViolation(ex))
        {
            // Evita di lasciare nel contesto un'entità non salvabile.
            _db.Entry(format).State = EntityState.Detached;
            throw GenerationFormatValidationException.DuplicateName();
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