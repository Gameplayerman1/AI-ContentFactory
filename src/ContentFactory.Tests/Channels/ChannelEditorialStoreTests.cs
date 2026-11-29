using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Channels;

public class ChannelEditorialStoreTests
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

    private static Channel NewChannel(string name = "TechDaily")
        => new(name, ChannelPlatform.YouTube, "Tecnologia", "Professionale", "it", DateTime.UtcNow);

    private static async Task<GenerationFormat> AddFormatAsync(ContentDbContext db, string name = "Short")
    {
        var format = new GenerationFormat(name, 5, 8, 3, 10, 60, 3, string.Empty, DateTime.UtcNow);
        await new GenerationFormatStore(db).AddAsync(format);
        return format;
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistEditorialContextAndFormat()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var format = await AddFormatAsync(db);
        var store = new ChannelStore(db);
        var channel = NewChannel();
        await store.AddAsync(channel);

        var loaded = await store.GetByIdAsync(channel.Id);
        Assert.NotNull(loaded);

        var updatedAt = DateTime.UtcNow.AddMinutes(5);
        loaded.SetEditorialContext("adulti curiosi", "tono pratico", "politica", format.Id, updatedAt);
        await store.UpdateAsync(loaded);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new ChannelStore(secondDb).GetByIdAsync(channel.Id);

        Assert.NotNull(saved);
        Assert.Equal("adulti curiosi", saved.Audience);
        Assert.Equal("tono pratico", saved.Guidelines);
        Assert.Equal("politica", saved.AvoidTopics);
        Assert.Equal(format.Id, saved.DefaultFormatId);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.UpdatedAtUtc.Kind);

        // I campi preesistenti non sono stati alterati.
        Assert.Equal("TechDaily", saved.Name);
        Assert.Equal(ChannelPlatform.YouTube, saved.Platform);
        Assert.Equal("Tecnologia", saved.Niche);
    }

    [Fact]
    public async Task AddAsync_ShouldPersistDefaultsWithNullFormat()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var channel = NewChannel();
        await new ChannelStore(db).AddAsync(channel);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new ChannelStore(secondDb).GetByIdAsync(channel.Id);

        Assert.NotNull(saved);
        Assert.Equal(string.Empty, saved.Audience);
        Assert.Equal(string.Empty, saved.Guidelines);
        Assert.Equal(string.Empty, saved.AvoidTopics);
        Assert.Null(saved.DefaultFormatId);

        var raw = await ScalarAsync(
            connection, $"SELECT typeof(DefaultFormatId) FROM Channels WHERE Id = {channel.Id};");
        Assert.Equal("null", raw);
    }

    [Fact]
    public async Task UpdateAsync_ShouldAllowClearingFormat()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var format = await AddFormatAsync(db);
        var store = new ChannelStore(db);
        var channel = NewChannel();
        await store.AddAsync(channel);

        var loaded = await store.GetByIdAsync(channel.Id);
        Assert.NotNull(loaded);
        loaded.SetEditorialContext("a", "g", "t", format.Id, DateTime.UtcNow);
        await store.UpdateAsync(loaded);

        loaded.SetEditorialContext("a", "g", "t", null, DateTime.UtcNow);
        await store.UpdateAsync(loaded);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new ChannelStore(secondDb).GetByIdAsync(channel.Id);

        Assert.NotNull(saved);
        Assert.Null(saved.DefaultFormatId);
    }

    [Fact]
    public async Task UpdateAsync_ShouldRejectNonExistingFormat()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new ChannelStore(db);
        var channel = NewChannel();
        await store.AddAsync(channel);

        var loaded = await store.GetByIdAsync(channel.Id);
        Assert.NotNull(loaded);
        loaded.SetEditorialContext("a", "g", "t", 999, DateTime.UtcNow);

        await Assert.ThrowsAsync<DbUpdateException>(() => store.UpdateAsync(loaded));
    }

    [Fact]
    public async Task Database_ShouldNotAllowDeletingFormatReferencedByChannel()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var format = await AddFormatAsync(db);
        var store = new ChannelStore(db);
        var channel = NewChannel();
        await store.AddAsync(channel);

        var loaded = await store.GetByIdAsync(channel.Id);
        Assert.NotNull(loaded);
        loaded.SetEditorialContext(string.Empty, string.Empty, string.Empty, format.Id, DateTime.UtcNow);
        await store.UpdateAsync(loaded);

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM GenerationFormats WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", format.Id);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync());
        Assert.Contains("FOREIGN KEY", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Il formato è ancora presente e il canale lo referenzia ancora.
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM GenerationFormats;"));
    }

    [Fact]
    public async Task Database_ShouldAllowDeletingFormatNotReferenced()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var format = await AddFormatAsync(db);

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM GenerationFormats WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", format.Id);

        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Schema_ShouldHaveNullableFormatColumnAndForeignKeyWithRestrict()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var notNull = await ScalarAsync(
            connection, "SELECT \"notnull\" FROM pragma_table_info('Channels') WHERE name = 'DefaultFormatId';");
        Assert.Equal(0L, notNull);

        var onDelete = await ScalarAsync(
            connection,
            "SELECT on_delete FROM pragma_foreign_key_list('Channels') WHERE \"table\" = 'GenerationFormats';");
        Assert.Equal("RESTRICT", onDelete);
    }
}