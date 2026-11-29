using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Ideas;

public class IdeaStoreTests
{
    private static async Task<(SqliteConnection Connection, ContentDbContext Db)>
        CreateDatabaseAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        // Le FK devono essere attive in modo esplicito per rendere deterministico il test.
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            await pragma.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<ContentDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ContentDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (connection, db);
    }

    private static ContentDbContext CreateSecondDb(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<ContentDbContext>()
            .UseSqlite(connection)
            .Options;

        return new ContentDbContext(options);
    }

    private static async Task<Channel> AddChannelAsync(
        ContentDbContext db, string name = "TechDaily", ChannelPlatform platform = ChannelPlatform.YouTube)
    {
        var channel = new Channel(
            name, platform, "Tecnologia", "Professionale", "it", DateTime.UtcNow);

        await new ChannelStore(db).AddAsync(channel);
        return channel;
    }

    private static async Task<object?> ScalarAsync(
        SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task AddAsync_ShouldPersistAndRetrieveIdea()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db);
        var store = new IdeaStore(db);
        var now = DateTime.UtcNow;

        var idea = new Idea(channel.Id, "Titolo", "Descrizione", now);

        await store.AddAsync(idea);

        var saved = await store.GetByIdAsync(idea.Id);

        Assert.NotNull(saved);
        Assert.True(saved.Id > 0);
        Assert.Equal(channel.Id, saved.ChannelId);
        Assert.Equal("Titolo", saved.Title);
        Assert.Equal("Descrizione", saved.Description);
        Assert.Equal(IdeaStatus.New, saved.Status);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnNullWhenMissing()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new IdeaStore(db);

        Assert.Null(await store.GetByIdAsync(999));
    }

    [Fact]
    public async Task AddAsync_ShouldRoundTripDataThroughNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db);
        var store = new IdeaStore(db);
        var now = DateTime.UtcNow;

        var idea = new Idea(channel.Id, "Titolo", "Descrizione", now);

        await store.AddAsync(idea);

        await using var secondDb = CreateSecondDb(connection);

        var saved = await secondDb.Ideas
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == idea.Id);

        Assert.NotNull(saved);
        Assert.Equal("Titolo", saved.Title);
        Assert.Equal(IdeaStatus.New, saved.Status);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(now, saved.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, saved.UpdatedAtUtc.Kind);
    }

    [Fact]
    public async Task AddAsync_ShouldStoreStatusAsText()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db);
        var store = new IdeaStore(db);

        var idea = new Idea(channel.Id, "Titolo", "Descrizione", DateTime.UtcNow);

        await store.AddAsync(idea);

        var result = await ScalarAsync(
            connection,
            "SELECT typeof(Status) || ':' || Status FROM Ideas WHERE Id = $id;",
            ("$id", idea.Id));

        Assert.Equal("text:New", result);
    }

    [Fact]
    public async Task AddAsync_ShouldRejectUnknownChannel()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new IdeaStore(db);

        var idea = new Idea(999, "Titolo", "Descrizione", DateTime.UtcNow);

        await Assert.ThrowsAsync<DbUpdateException>(() => store.AddAsync(idea));
    }

    [Fact]
    public async Task ListByChannelAsync_ShouldFilterByChannelAndOrderByCreatedAtThenIdDescending()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db, "TechDaily");
        var other = await AddChannelAsync(db, "Altro", ChannelPlatform.TikTok);
        var store = new IdeaStore(db);
        var t0 = DateTime.UtcNow;

        var oldest = new Idea(channel.Id, "Vecchia", string.Empty, t0);
        var newerFirst = new Idea(channel.Id, "Recente A", string.Empty, t0.AddMinutes(1));
        var newerSecond = new Idea(channel.Id, "Recente B", string.Empty, t0.AddMinutes(1));
        var foreign = new Idea(other.Id, "Di un altro canale", string.Empty, t0.AddMinutes(2));

        await store.AddAsync(oldest);
        await store.AddAsync(newerFirst);
        await store.AddAsync(newerSecond);
        await store.AddAsync(foreign);

        var list = await store.ListByChannelAsync(channel.Id);

        // Stessa data: l'Id maggiore (inserito dopo) viene prima.
        Assert.Equal(
            new[] { "Recente B", "Recente A", "Vecchia" },
            list.Select(i => i.Title).ToArray());
    }

    [Fact]
    public async Task ListByChannelAsync_ShouldReturnEmptyWhenNoIdeas()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db);
        var store = new IdeaStore(db);

        var list = await store.ListByChannelAsync(channel.Id);

        Assert.Empty(list);
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistChangesVisibleToNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = await AddChannelAsync(db);
        var store = new IdeaStore(db);
        var now = DateTime.UtcNow;

        var idea = new Idea(channel.Id, "Titolo", "Descrizione", now);
        await store.AddAsync(idea);

        var loaded = await store.GetByIdAsync(idea.Id);
        Assert.NotNull(loaded);

        var updatedAt = now.AddMinutes(5);

        loaded.Update("Nuovo titolo", "Nuova descrizione", updatedAt);
        loaded.SetStatus(IdeaStatus.Approved, updatedAt);

        await store.UpdateAsync(loaded);

        await using var secondDb = CreateSecondDb(connection);

        var saved = await secondDb.Ideas
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == idea.Id);

        Assert.NotNull(saved);
        Assert.Equal("Nuovo titolo", saved.Title);
        Assert.Equal("Nuova descrizione", saved.Description);
        Assert.Equal(IdeaStatus.Approved, saved.Status);
        Assert.Equal(channel.Id, saved.ChannelId);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.UpdatedAtUtc.Kind);
    }

    [Fact]
    public async Task Schema_ShouldContainIdeasTableAndNonUniqueChannelStatusIndex()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var table = await ScalarAsync(
            connection,
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'Ideas';");

        Assert.Equal("Ideas", table);

        var isUnique = await ScalarAsync(
            connection,
            "SELECT \"unique\" FROM pragma_index_list('Ideas') WHERE name = 'IX_Ideas_ChannelId_Status';");

        Assert.Equal(0L, isUnique);

        var columns = await ScalarAsync(
            connection,
            "SELECT group_concat(name, ',') FROM " +
            "(SELECT name FROM pragma_index_info('IX_Ideas_ChannelId_Status') ORDER BY seqno);");

        Assert.Equal("ChannelId,Status", columns);
    }
}