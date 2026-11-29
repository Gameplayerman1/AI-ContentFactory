
using ContentFactory.Core.Channels;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Channels;

public class ChannelStoreTests
{
    private static async Task<(SqliteConnection Connection, ContentDbContext Db)>
        CreateDatabaseAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ContentDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ContentDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (connection, db);
    }

    [Fact]
    public async Task AddAsync_ShouldPersistAndRetrieveChannel()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var channel = new Channel(
            "TechDaily",
            ChannelPlatform.YouTube,
            "Tecnologia",
            "Professionale",
            "it",
            now);

        await store.AddAsync(channel);

        var savedChannel = await store.GetByIdAsync(channel.Id);

        Assert.NotNull(savedChannel);
        Assert.True(savedChannel.Id > 0);
        Assert.Equal("TechDaily", savedChannel.Name);
        Assert.Equal(ChannelPlatform.YouTube, savedChannel.Platform);
        Assert.Equal("Tecnologia", savedChannel.Niche);
        Assert.True(savedChannel.IsActive);
        Assert.Equal(now, savedChannel.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, savedChannel.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task AddAsync_ShouldRejectDuplicateNameOnSamePlatform()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var first = new Channel(
            "TechDaily", ChannelPlatform.YouTube,
            "Tecnologia", "Professionale", "it", now);

        await store.AddAsync(first);

        var duplicate = new Channel(
            "techdaily", ChannelPlatform.YouTube,
            "Tecnologia", "Informale", "it", now);

        await Assert.ThrowsAsync<ChannelValidationException>(
            () => store.AddAsync(duplicate));

        var channels = await store.ListAsync();

        Assert.Single(channels);
        Assert.Equal("TechDaily", channels[0].Name);
    }

    [Fact]
    public async Task AddAsync_ShouldAllowSameNameOnDifferentPlatforms()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var youtube = new Channel(
            "TechDaily", ChannelPlatform.YouTube,
            "Tecnologia", "Professionale", "it", now);

        var tiktok = new Channel(
            "TechDaily", ChannelPlatform.TikTok,
            "Tecnologia", "Informale", "it", now);

        await store.AddAsync(youtube);
        await store.AddAsync(tiktok);

        var channels = await store.ListAsync();

        Assert.Equal(2, channels.Count);
    }

    [Fact]
    public async Task NameExistsAsync_ShouldRespectPlatformAndExcludedId()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var channel = new Channel(
            "TechDaily", ChannelPlatform.YouTube,
            "Tecnologia", "Professionale", "it", now);

        await store.AddAsync(channel);

        Assert.True(await store.NameExistsAsync(
            ChannelPlatform.YouTube, "techdaily", null));

        Assert.False(await store.NameExistsAsync(
            ChannelPlatform.YouTube, "TechDaily", channel.Id));

        Assert.False(await store.NameExistsAsync(
            ChannelPlatform.TikTok, "TechDaily", null));
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistChanges()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var channel = new Channel(
            "TechDaily", ChannelPlatform.YouTube,
            "Tecnologia", "Professionale", "it", now);

        await store.AddAsync(channel);

        var loaded = await store.GetByIdAsync(channel.Id);
        Assert.NotNull(loaded);

        var updatedAt = now.AddMinutes(5);

        loaded.Update(
            "TechWorld",
            "Informatica",
            "Informale",
            "en",
            updatedAt);

        await store.UpdateAsync(loaded);

        var saved = await store.GetByIdAsync(channel.Id);

        Assert.NotNull(saved);
        Assert.Equal("TechWorld", saved.Name);
        Assert.Equal("Informatica", saved.Niche);
        Assert.Equal("Informale", saved.Tone);
        Assert.Equal("en", saved.Language);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpdateAsync_ShouldRejectDuplicateName()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var now = DateTime.UtcNow;

        var first = new Channel(
            "TechDaily", ChannelPlatform.YouTube,
            "Tecnologia", "Professionale", "it", now);

        var second = new Channel(
            "TechWorld", ChannelPlatform.YouTube,
            "Tecnologia", "Informale", "it", now);

        await store.AddAsync(first);
        await store.AddAsync(second);

        var loaded = await store.GetByIdAsync(second.Id);
        Assert.NotNull(loaded);

        loaded.Update(
            "techdaily",
            "Tecnologia",
            "Informale",
            "it",
            now.AddMinutes(5));

        await Assert.ThrowsAsync<ChannelValidationException>(
            () => store.UpdateAsync(loaded));

        var channels = await store.ListAsync();

        Assert.Equal(2, channels.Count);
        Assert.Contains(channels, c => c.Name == "TechDaily");
        Assert.Contains(channels, c => c.Name == "TechWorld");
    }

    [Fact]
    public async Task AddAsync_ShouldRoundTripDataThroughNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var now = DateTime.UtcNow;
        var store = new ChannelStore(db);

        var channel = new Channel(
            "TechDaily",
            ChannelPlatform.YouTube,
            "Tecnologia",
            "Professionale",
            "it",
            now);

        await store.AddAsync(channel);

        var options = new DbContextOptionsBuilder<ContentDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var secondDb = new ContentDbContext(options);

        var saved = await secondDb.Channels
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == channel.Id);

        Assert.NotNull(saved);
        Assert.Equal("TechDaily", saved.Name);
        Assert.Equal(ChannelPlatform.YouTube, saved.Platform);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task AddAsync_ShouldStorePlatformAsText()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);

        var channel = new Channel(
            "TechDaily",
            ChannelPlatform.YouTube,
            "Tecnologia",
            "Professionale",
            "it",
            DateTime.UtcNow);

        await store.AddAsync(channel);

        await using var command = connection.CreateCommand();

        command.CommandText =
            "SELECT typeof(Platform) || ':' || Platform FROM Channels WHERE Id = $id;";

        command.Parameters.AddWithValue("$id", channel.Id);

        var result = await command.ExecuteScalarAsync();

        Assert.Equal("text:YouTube", result);
    }
}
