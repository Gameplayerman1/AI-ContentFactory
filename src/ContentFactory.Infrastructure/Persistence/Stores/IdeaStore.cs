using ContentFactory.Core.Ideas;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class IdeaStore : IIdeaStore
{
    private readonly ContentDbContext _db;

    public IdeaStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<Idea?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        => _db.Ideas.FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Idea>> ListByChannelAsync(
        int channelId, CancellationToken cancellationToken = default)
        => await _db.Ideas
            .AsNoTracking()
            .Where(i => i.ChannelId == channelId)
            .OrderByDescending(i => i.CreatedAtUtc)
            .ThenByDescending(i => i.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(Idea idea, CancellationToken cancellationToken = default)
    {
        _db.Ideas.Add(idea);
        await _db.SaveChangesAsync(cancellationToken);
    }

    // Un solo SaveChanges: EF lo esegue in un'unica transazione.
    public async Task AddRangeAsync(IReadOnlyList<Idea> ideas, CancellationToken cancellationToken = default)
    {
        _db.Ideas.AddRange(ideas);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Evita di lasciare nel contesto entità non salvabili.
            foreach (var idea in ideas)
            {
                _db.Entry(idea).State = EntityState.Detached;
            }

            throw;
        }
    }

    /// <remarks>
    /// Presuppone che <paramref name="idea"/> sia già tracciata dal DbContext
    /// (caricata tramite <see cref="GetByIdAsync"/>): vengono salvate le sole modifiche rilevate.
    /// </remarks>
    public Task UpdateAsync(Idea idea, CancellationToken cancellationToken = default)
        => _db.SaveChangesAsync(cancellationToken);
}