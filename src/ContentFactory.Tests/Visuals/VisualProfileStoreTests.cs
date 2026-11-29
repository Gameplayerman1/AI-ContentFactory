using ContentFactory.Core.Visuals;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Visuals;

public class VisualProfileStoreTests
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

    private static VisualProfile NewProfile(string name, DateTime? now = null)
        => new(name, "illustration", "watercolor", "pastel", "soft light", "blurry", now ?? DateTime.UtcNow);

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task AddAsync_ShouldPersistAndRoundTripThroughNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var now = DateTime.UtcNow;
        var profile = NewProfile("Storybook", now);

        await new VisualProfileStore(db).AddAsync(profile);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new VisualProfileStore(secondDb).GetByIdAsync(profile.Id);

        Assert.NotNull(saved);
        Assert.True(saved.Id > 0);
        Assert.Equal("Storybook", saved.Name);
        Assert.Equal("illustration", saved.Style);
        Assert.Equal("watercolor", saved.Technique);
        Assert.Equal("pastel", saved.Palette);
        Assert.Equal("soft light", saved.Lighting);
        Assert.Equal("blurry", saved.NegativePrompt);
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

        Assert.Null(await new VisualProfileStore(db).GetByIdAsync(999));
    }

    [Fact]
    public async Task ListAsync_ShouldOrderByNameIgnoringCase()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new VisualProfileStore(db);
        await store.AddAsync(NewProfile("Zeta"));
        await store.AddAsync(NewProfile("alfa"));
        await store.AddAsync(NewProfile("Beta"));

        var list = await store.ListAsync();

        Assert.Equal(new[] { "alfa", "Beta", "Zeta" }, list.Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task NameExistsAsync_ShouldIgnoreCaseAndRespectExcludedId()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new VisualProfileStore(db);
        var profile = NewProfile("Storybook");
        await store.AddAsync(profile);

        Assert.True(await store.NameExistsAsync("storybook", null));
        Assert.True(await store.NameExistsAsync("STORYBOOK", 999));
        Assert.False(await store.NameExistsAsync("Storybook", profile.Id));
        Assert.False(await store.NameExistsAsync("Altro", null));
    }

    [Fact]
    public async Task AddAsync_ShouldRejectDuplicateNameIgnoringCase_AndContextStaysUsable()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new VisualProfileStore(db);
        await store.AddAsync(NewProfile("Storybook"));

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => store.AddAsync(NewProfile("storybook")));
        Assert.Equal(nameof(VisualProfile.Name), ex.Field);

        var list = await store.ListAsync();
        Assert.Single(list);
        Assert.Equal("Storybook", list[0].Name);

        await store.AddAsync(NewProfile("Cinematic"));
        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistChangesVisibleToNewDbContext()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new VisualProfileStore(db);
        var now = DateTime.UtcNow;
        var profile = NewProfile("Storybook", now);
        await store.AddAsync(profile);

        var loaded = await store.GetByIdAsync(profile.Id);
        Assert.NotNull(loaded);

        var updatedAt = now.AddMinutes(5);
        loaded.Update("Cinematic", "film still", "", "teal and orange", "dramatic", "cartoon", updatedAt);
        loaded.SetActive(false, updatedAt);
        await store.UpdateAsync(loaded);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new VisualProfileStore(secondDb).GetByIdAsync(profile.Id);

        Assert.NotNull(saved);
        Assert.Equal("Cinematic", saved.Name);
        Assert.Equal("film still", saved.Style);
        Assert.Equal(string.Empty, saved.Technique);
        Assert.Equal("teal and orange", saved.Palette);
        Assert.Equal("dramatic", saved.Lighting);
        Assert.Equal("cartoon", saved.NegativePrompt);
        Assert.False(saved.IsActive);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpdateAsync_ShouldRejectDuplicateName()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new VisualProfileStore(db);
        await store.AddAsync(NewProfile("Primo"));
        var second = NewProfile("Secondo");
        await store.AddAsync(second);

        var loaded = await store.GetByIdAsync(second.Id);
        Assert.NotNull(loaded);
        loaded.Update("primo", "s", "", "", "", "", DateTime.UtcNow);

        await Assert.ThrowsAsync<VisualProfileValidationException>(() => store.UpdateAsync(loaded));

        var names = (await store.ListAsync()).Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "Primo", "Secondo" }, names);
    }

    [Fact]
    public async Task Schema_ShouldHaveNoCaseNameColumnAndUniqueNameIndex()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var sql = (string?)await ScalarAsync(
            connection, "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'VisualProfiles';");
        Assert.NotNull(sql);
        Assert.Contains("COLLATE NOCASE", sql, StringComparison.OrdinalIgnoreCase);

        var isUnique = await ScalarAsync(
            connection,
            "SELECT \"unique\" FROM pragma_index_list('VisualProfiles') WHERE name = 'IX_VisualProfiles_Name';");
        Assert.Equal(1L, isUnique);
    }
}