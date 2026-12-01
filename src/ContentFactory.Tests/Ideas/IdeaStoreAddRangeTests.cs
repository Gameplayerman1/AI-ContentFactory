using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Ideas;

public class IdeaStoreAddRangeTests
{
    private static async Task<(SqliteConnection Connection, DbContextOptions<ContentDbContext> Options)> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ContentDbContext>().UseSqlite(connection).Options;
        await using var db = new ContentDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (connection, options);
    }

    private static async Task<int> AddChannelAsync(DbContextOptions<ContentDbContext> options)
    {
        await using var db = new ContentDbContext(options);
        var channel = new Channel("Canale", ChannelPlatform.YouTube, "Tech", string.Empty, "it", DateTime.UtcNow);
        await new ChannelStore(db).AddAsync(channel);
        return channel.Id;
    }

    [Fact]
    public async Task AddRange_SavesAllIdeasWithIdsInOneOperation()
    {
        var (connection, options) = await CreateAsync();
        await using var connectionScope = connection;
        var channelId = await AddChannelAsync(options);

        var ideas = new[]
        {
            new Idea(channelId, "Uno", "d1", DateTime.UtcNow),
            new Idea(channelId, "Due", "d2", DateTime.UtcNow)
        };

        await using (var db = new ContentDbContext(options))
        {
            await new IdeaStore(db).AddRangeAsync(ideas);
        }

        Assert.All(ideas, i => Assert.True(i.Id > 0));

        await using var verify = new ContentDbContext(options);
        var saved = await new IdeaStore(verify).ListByChannelAsync(channelId);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, i => Assert.Equal(IdeaStatus.New, i.Status));
    }

    [Fact]
    public async Task AddRange_WhenOneIdeaCannotBeSaved_SavesNoneAndDetachesThem()
    {
        var (connection, options) = await CreateAsync();
        await using var connectionScope = connection;
        var channelId = await AddChannelAsync(options);

        var ideas = new[]
        {
            new Idea(channelId, "Valida", string.Empty, DateTime.UtcNow),
            new Idea(999, "Canale inesistente", string.Empty, DateTime.UtcNow)
        };

        await using (var db = new ContentDbContext(options))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => new IdeaStore(db).AddRangeAsync(ideas));

            Assert.Empty(db.ChangeTracker.Entries<Idea>());
        }

        await using var verify = new ContentDbContext(options);
        Assert.Empty(await new IdeaStore(verify).ListByChannelAsync(channelId));
    }
}
