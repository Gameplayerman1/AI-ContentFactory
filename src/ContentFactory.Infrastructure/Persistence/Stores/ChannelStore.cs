using ContentFactory.Core.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence.Stores;

public class ChannelStore : IChannelStore
{
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintUnique = 2067;

    private const string PlatformColumn = "Channels.Platform";
    private const string NameColumn = "Channels.Name";

    private readonly ContentDbContext _db;

    public ChannelStore(ContentDbContext db)
    {
        _db = db;
    }

    public Task<Channel?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
        => _db.Channels.FirstOrDefaultAsync(
            c => c.Id == id,
            cancellationToken);

    public async Task<IReadOnlyList<Channel>> ListAsync(
        CancellationToken cancellationToken = default)
        => await _db.Channels
            .AsNoTracking()
            .OrderBy(c => c.Platform)
            .ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);

    public Task<bool> NameExistsAsync(
        ChannelPlatform platform,
        string name,
        int? excludeId,
        CancellationToken cancellationToken = default)
        => _db.Channels.AnyAsync(
            c => c.Platform == platform
                 && c.Name == name
                 && (excludeId == null || c.Id != excludeId),
            cancellationToken);

    public async Task AddAsync(
        Channel channel,
        CancellationToken cancellationToken = default)
    {
        _db.Channels.Add(channel);
        await SaveAsync(channel, cancellationToken);
    }

    /// <remarks>
    /// Presuppone che channel sia già tracciato dal DbContext,
    /// ad esempio perché caricato tramite GetByIdAsync.
    /// </remarks>
    public Task UpdateAsync(
        Channel channel,
        CancellationToken cancellationToken = default)
        => SaveAsync(channel, cancellationToken);

    private async Task SaveAsync(
        Channel channel,
        CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsChannelNameUniqueViolation(ex))
        {
            _db.Entry(channel).State = EntityState.Detached;
            throw ChannelValidationException.DuplicateName();
        }
    }

    private static bool IsChannelNameUniqueViolation(DbUpdateException ex)
        => ex.InnerException is SqliteException
        {
            SqliteErrorCode: SqliteConstraint,
            SqliteExtendedErrorCode: SqliteConstraintUnique
        } sqliteEx
        && sqliteEx.Message.Contains(
            PlatformColumn,
            StringComparison.Ordinal)
        && sqliteEx.Message.Contains(
            NameColumn,
            StringComparison.Ordinal);
}