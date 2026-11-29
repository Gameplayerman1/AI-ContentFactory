using ContentFactory.Core.Scripting;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class ScriptStore : IScriptStore
{
    private readonly ContentDbContext _db;

    public ScriptStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<Script?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => _db.Scripts
            .Include(s => s.Scenes.OrderBy(scene => scene.Order))
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Script>> ListByIdeaAsync(
        int ideaId, CancellationToken cancellationToken = default)
        => await _db.Scripts
            .AsNoTracking()
            .Where(s => s.IdeaId == ideaId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ThenByDescending(s => s.Id)
            .ToListAsync(cancellationToken);

    public Task<Script?> FindBySourceJobAsync(int jobId, CancellationToken cancellationToken = default)
        => _db.Scripts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SourceJobId == jobId, cancellationToken);

    public async Task AddAsync(Script script, CancellationToken cancellationToken = default)
    {
        _db.Scripts.Add(script);
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <remarks>
    /// Presuppone che <paramref name="script"/> sia già tracciato dal DbContext con le sue scene
    /// (caricato tramite <see cref="GetByIdAsync"/>): vengono salvate le sole modifiche rilevate,
    /// comprese le scene eliminate e quelle inserite.
    /// </remarks>
    public Task UpdateAsync(Script script, CancellationToken cancellationToken = default)
        => _db.SaveChangesAsync(cancellationToken);
}