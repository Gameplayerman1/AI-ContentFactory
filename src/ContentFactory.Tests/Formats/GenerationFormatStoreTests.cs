using ContentFactory.Core.Formats;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Formats;

public class GenerationFormatStoreTests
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

    private static ContentDbContext CreateSecondDb(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<ContentDbContext>()
            .UseSqlite(connection)
            .Options;

        return new ContentDbContext(options);
    }

    private static GenerationFormat NewFormat(string name, DateTime? now = null)
        => new(name, 5, 8, 3, 10, 60, 3, "chiusura con invito", now ?? DateTime.UtcNow);

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task AddAsync_ShouldPersistAllFieldsThroughNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var now = DateTime.UtcNow;
        var format = NewFormat("Short", now);

        await new GenerationFormatStore(db).AddAsync(format);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new GenerationFormatStore(secondDb).GetByIdAsync(format.Id);

        Assert.NotNull(saved);
        Assert.True(saved.Id > 0);
        Assert.Equal("Short", saved.Name);
        Assert.Equal(5, saved.MinScenes);
        Assert.Equal(8, saved.MaxScenes);
        Assert.Equal(3, saved.MinSceneSeconds);
        Assert.Equal(10, saved.MaxSceneSeconds);
        Assert.Equal(60, saved.MaxTotalSeconds);
        Assert.Equal(3, saved.HookTargetSeconds);
        Assert.Equal("chiusura con invito", saved.Instructions);
        Assert.True(saved.IsActive);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(now, saved.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, saved.UpdatedAtUtc.Kind);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnNullWhenMissing()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        Assert.Null(await new GenerationFormatStore(db).GetByIdAsync(999));
    }

    [Fact]
    public async Task Database_ShouldNotContainDefaultFormat()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        Assert.Empty(await new GenerationFormatStore(db).ListAsync());
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT COUNT(*) FROM GenerationFormats;"));
    }

    [Fact]
    public async Task ListAsync_ShouldOrderByNameIgnoringCase()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        await store.AddAsync(NewFormat("Zeta"));
        await store.AddAsync(NewFormat("alfa"));
        await store.AddAsync(NewFormat("Beta"));

        var list = await store.ListAsync();

        Assert.Equal(new[] { "alfa", "Beta", "Zeta" }, list.Select(f => f.Name).ToArray());
    }

    [Fact]
    public async Task NameExistsAsync_ShouldIgnoreCaseAndRespectExcludedId()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        var format = NewFormat("Short");
        await store.AddAsync(format);

        Assert.True(await store.NameExistsAsync("short", null));
        Assert.True(await store.NameExistsAsync("SHORT", 999));
        Assert.False(await store.NameExistsAsync("Short", format.Id));
        Assert.False(await store.NameExistsAsync("Altro", null));
    }

    [Fact]
    public async Task AddAsync_ShouldRejectDuplicateNameIgnoringCase_AndContextStaysUsable()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        await store.AddAsync(NewFormat("Short"));

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => store.AddAsync(NewFormat("short")));
        Assert.Equal(nameof(GenerationFormat.Name), ex.Field);

        var list = await store.ListAsync();
        Assert.Single(list);
        Assert.Equal("Short", list[0].Name);

        await store.AddAsync(NewFormat("Lungo"));
        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistChangesVisibleToNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        var now = DateTime.UtcNow;
        var format = NewFormat("Short", now);
        await store.AddAsync(format);

        var loaded = await store.GetByIdAsync(format.Id);
        Assert.NotNull(loaded);

        var updatedAt = now.AddMinutes(5);
        loaded.Update("Lungo", 2, 4, 10, 30, 120, 0, "", updatedAt);
        await store.UpdateAsync(loaded);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new GenerationFormatStore(secondDb).GetByIdAsync(format.Id);

        Assert.NotNull(saved);
        Assert.Equal("Lungo", saved.Name);
        Assert.Equal((2, 4, 10, 30, 120, 0),
            (saved.MinScenes, saved.MaxScenes, saved.MinSceneSeconds, saved.MaxSceneSeconds, saved.MaxTotalSeconds, saved.HookTargetSeconds));
        Assert.Equal(string.Empty, saved.Instructions);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistActivationToggle()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        var format = NewFormat("Short");
        await store.AddAsync(format);

        var loaded = await store.GetByIdAsync(format.Id);
        Assert.NotNull(loaded);
        loaded.SetActive(false, DateTime.UtcNow);
        await store.UpdateAsync(loaded);

        await using (var secondDb = CreateSecondDb(connection))
        {
            var off = await new GenerationFormatStore(secondDb).GetByIdAsync(format.Id);
            Assert.NotNull(off);
            Assert.False(off.IsActive);
        }

        loaded.SetActive(true, DateTime.UtcNow);
        await store.UpdateAsync(loaded);

        await using var thirdDb = CreateSecondDb(connection);
        var on = await new GenerationFormatStore(thirdDb).GetByIdAsync(format.Id);
        Assert.NotNull(on);
        Assert.True(on.IsActive);
    }

    [Fact]
    public async Task UpdateAsync_ShouldRejectDuplicateName()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new GenerationFormatStore(db);
        await store.AddAsync(NewFormat("Primo"));
        var second = NewFormat("Secondo");
        await store.AddAsync(second);

        var loaded = await store.GetByIdAsync(second.Id);
        Assert.NotNull(loaded);
        loaded.Update("primo", 5, 8, 3, 10, 60, 3, "", DateTime.UtcNow);

        await Assert.ThrowsAsync<GenerationFormatValidationException>(() => store.UpdateAsync(loaded));

        var names = (await store.ListAsync()).Select(f => f.Name).ToArray();
        Assert.Equal(new[] { "Primo", "Secondo" }, names);
    }

    [Fact]
    public async Task Schema_ShouldHaveNoCaseNameColumnAndUniqueNameIndex()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var sql = (string?)await ScalarAsync(
            connection, "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'GenerationFormats';");
        Assert.NotNull(sql);
        Assert.Contains("COLLATE NOCASE", sql, StringComparison.OrdinalIgnoreCase);

        var isUnique = await ScalarAsync(
            connection,
            "SELECT \"unique\" FROM pragma_index_list('GenerationFormats') WHERE name = 'IX_GenerationFormats_Name';");
        Assert.Equal(1L, isUnique);
    }
}