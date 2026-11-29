using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Scripting;

public class ScriptStoreTests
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

    private static async Task<Idea> AddIdeaAsync(ContentDbContext db, string title = "Idea")
    {
        var channel = new Channel(
            $"Canale {title}", ChannelPlatform.YouTube, "Tecnologia", "Professionale", "it", DateTime.UtcNow);
        await new ChannelStore(db).AddAsync(channel);

        var idea = new Idea(channel.Id, title, "Descrizione", DateTime.UtcNow);
        await new IdeaStore(db).AddAsync(idea);
        return idea;
    }

    private static List<SceneInput> Scenes(int count, string prefix = "Narrazione")
        => Enumerable.Range(1, count)
            .Select(i => new SceneInput($"{prefix} {i}", $"Visuale {i}", 10 + i))
            .ToList();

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
    public async Task AddAsync_ShouldPersistScriptWithScenesInOrder()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var now = DateTime.UtcNow;

        var script = new Script(idea.Id, "Titolo", "Hook", now);
        script.ReplaceScenes(Scenes(3), now);

        await new ScriptStore(db).AddAsync(script);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new ScriptStore(secondDb).GetByIdAsync(script.Id);

        Assert.NotNull(saved);
        Assert.Equal(idea.Id, saved.IdeaId);
        Assert.Equal("Titolo", saved.Title);
        Assert.Equal("Hook", saved.Hook);
        Assert.Equal(ScriptStatus.Draft, saved.Status);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, saved.UpdatedAtUtc.Kind);

        Assert.Equal(3, saved.Scenes.Count);
        Assert.Equal(new[] { 1, 2, 3 }, saved.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal("Narrazione 2", saved.Scenes[1].Narration);
        Assert.Equal("Visuale 2", saved.Scenes[1].VisualDescription);
        Assert.Equal(12, saved.Scenes[1].EstimatedDurationSeconds);
        Assert.All(saved.Scenes, s => Assert.Equal(script.Id, s.ScriptId));
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnNullWhenMissing()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        Assert.Null(await new ScriptStore(db).GetByIdAsync(999));
    }

    [Fact]
    public async Task AddAsync_ShouldStoreStatusAsText()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var script = new Script(idea.Id, "Titolo", string.Empty, DateTime.UtcNow);

        await new ScriptStore(db).AddAsync(script);

        var result = await ScalarAsync(
            connection,
            "SELECT typeof(Status) || ':' || Status FROM Scripts WHERE Id = $id;",
            ("$id", script.Id));

        Assert.Equal("text:Draft", result);
    }

    [Fact]
    public async Task AddAsync_ShouldRejectUnknownIdea()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var script = new Script(999, "Titolo", string.Empty, DateTime.UtcNow);

        await Assert.ThrowsAsync<DbUpdateException>(() => new ScriptStore(db).AddAsync(script));
    }

    [Fact]
    public async Task ListByIdeaAsync_ShouldFilterByIdeaOrderDescendingAndOmitScenes()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db, "Idea A");
        var other = await AddIdeaAsync(db, "Idea B");
        var store = new ScriptStore(db);
        var t0 = DateTime.UtcNow;

        var oldest = new Script(idea.Id, "Vecchio", string.Empty, t0);
        var newerFirst = new Script(idea.Id, "Recente A", string.Empty, t0.AddMinutes(1));
        var newerSecond = new Script(idea.Id, "Recente B", string.Empty, t0.AddMinutes(1));
        newerSecond.ReplaceScenes(Scenes(2), t0.AddMinutes(1));
        var foreign = new Script(other.Id, "Di un'altra idea", string.Empty, t0.AddMinutes(2));

        await store.AddAsync(oldest);
        await store.AddAsync(newerFirst);
        await store.AddAsync(newerSecond);
        await store.AddAsync(foreign);

        var list = await store.ListByIdeaAsync(idea.Id);

        // Stessa data: l'Id maggiore (inserito dopo) viene prima.
        Assert.Equal(
            new[] { "Recente B", "Recente A", "Vecchio" },
            list.Select(s => s.Title).ToArray());
        Assert.All(list, s => Assert.Empty(s.Scenes));
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistHeaderAndStatusChanges()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var now = DateTime.UtcNow;

        var script = new Script(idea.Id, "Titolo", "Hook", now);
        script.ReplaceScenes(Scenes(2), now);
        await new ScriptStore(db).AddAsync(script);

        var updatedAt = now.AddMinutes(5);

        await using (var editDb = CreateSecondDb(connection))
        {
            var store = new ScriptStore(editDb);
            var loaded = await store.GetByIdAsync(script.Id);
            Assert.NotNull(loaded);

            loaded.Update("Nuovo titolo", "Nuovo hook", updatedAt);
            loaded.SetStatus(ScriptStatus.Approved, updatedAt);
            await store.UpdateAsync(loaded);
        }

        await using var verifyDb = CreateSecondDb(connection);
        var saved = await new ScriptStore(verifyDb).GetByIdAsync(script.Id);

        Assert.NotNull(saved);
        Assert.Equal("Nuovo titolo", saved.Title);
        Assert.Equal("Nuovo hook", saved.Hook);
        Assert.Equal(ScriptStatus.Approved, saved.Status);
        Assert.Equal(idea.Id, saved.IdeaId);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(updatedAt, saved.UpdatedAtUtc);
        Assert.Equal(2, saved.Scenes.Count);
    }

    // Test critico: sostituendo le scene, i nuovi Order si sovrappongono a quelli appena eliminati
    // e l'indice univoco (ScriptId, Order) non deve generare conflitti.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task UpdateAsync_ShouldReplaceScenesWithOverlappingOrders(int newCount)
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var now = DateTime.UtcNow;

        var script = new Script(idea.Id, "Titolo", string.Empty, now);
        script.ReplaceScenes(Scenes(3, "Vecchia"), now);
        await new ScriptStore(db).AddAsync(script);

        await using (var editDb = CreateSecondDb(connection))
        {
            var store = new ScriptStore(editDb);
            var loaded = await store.GetByIdAsync(script.Id);
            Assert.NotNull(loaded);

            loaded.ReplaceScenes(Scenes(newCount, "Nuova"), now.AddMinutes(5));
            await store.UpdateAsync(loaded);
        }

        await using var verifyDb = CreateSecondDb(connection);
        var saved = await new ScriptStore(verifyDb).GetByIdAsync(script.Id);

        Assert.NotNull(saved);
        Assert.Equal(newCount, saved.Scenes.Count);
        Assert.Equal(Enumerable.Range(1, newCount).ToArray(), saved.Scenes.Select(s => s.Order).ToArray());
        Assert.All(saved.Scenes, s => Assert.StartsWith("Nuova", s.Narration));

        // Nessuna scena vecchia rimasta nel database.
        var total = await ScalarAsync(
            connection,
            "SELECT COUNT(*) FROM Scenes WHERE ScriptId = $id;",
            ("$id", script.Id));

        Assert.Equal((long)newCount, total);
    }

    [Fact]
    public async Task Schema_ShouldContainUniqueScriptOrderIndexOnScenes()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var isUnique = await ScalarAsync(
            connection,
            "SELECT \"unique\" FROM pragma_index_list('Scenes') WHERE name = 'IX_Scenes_ScriptId_Order';");

        Assert.Equal(1L, isUnique);

        var columns = await ScalarAsync(
            connection,
            "SELECT group_concat(name, ',') FROM " +
            "(SELECT name FROM pragma_index_info('IX_Scenes_ScriptId_Order') ORDER BY seqno);");

        Assert.Equal("ScriptId,Order", columns);
    }

    // Un errore durante UpdateAsync, dopo la sostituzione delle scene, deve annullare l'intera operazione:
    // SaveChanges esegue DELETE e INSERT nella stessa transazione, quindi le scene precedenti restano intatte.
    [Fact]
    public async Task UpdateAsync_ShouldRollbackAndKeepOriginalScenesWhenSqliteFails()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var now = DateTime.UtcNow;

        var script = new Script(idea.Id, "Titolo", "Hook", now);
        script.ReplaceScenes(Scenes(3, "Vecchia"), now);
        await new ScriptStore(db).AddAsync(script);

        // Stato di riferimento letto dal database prima dell'errore.
        await using var beforeDb = CreateSecondDb(connection);
        var before = await new ScriptStore(beforeDb).GetByIdAsync(script.Id);
        Assert.NotNull(before);
        var expectedScenes = before.Scenes
            .Select(s => (s.Id, s.Order, s.Narration, s.VisualDescription, s.EstimatedDurationSeconds))
            .ToList();
        Assert.Equal(3, expectedScenes.Count);

        // Il trigger fa fallire l'inserimento delle nuove scene, che vengono eseguite dopo l'eliminazione delle vecchie.
        // Colpisce solo le narrazioni che iniziano per "Nuova", quindi non interferisce con i dati esistenti.
        await ScalarAsync(
            connection,
            "CREATE TRIGGER fail_new_scene_insert BEFORE INSERT ON Scenes " +
            "WHEN NEW.Narration LIKE 'Nuova%' " +
            "BEGIN SELECT RAISE(ABORT, 'Errore simulato'); END;");

        await using (var editDb = CreateSecondDb(connection))
        {
            var store = new ScriptStore(editDb);
            var loaded = await store.GetByIdAsync(script.Id);
            Assert.NotNull(loaded);

            loaded.Update("Titolo modificato", "Hook modificato", now.AddMinutes(5));
            loaded.ReplaceScenes(Scenes(2, "Nuova"), now.AddMinutes(5));

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => store.UpdateAsync(loaded));

            var sqliteEx = Assert.IsType<SqliteException>(ex.InnerException);
            Assert.Contains("Errore simulato", sqliteEx.Message);
        }

        // Verifica con un DbContext nuovo: nulla di quanto tentato è stato salvato.
        await using var verifyDb = CreateSecondDb(connection);
        var saved = await new ScriptStore(verifyDb).GetByIdAsync(script.Id);

        Assert.NotNull(saved);

        var actualScenes = saved.Scenes
            .Select(s => (s.Id, s.Order, s.Narration, s.VisualDescription, s.EstimatedDurationSeconds))
            .ToList();

        Assert.Equal(expectedScenes, actualScenes);
        Assert.All(saved.Scenes, s => Assert.StartsWith("Vecchia", s.Narration));

        // Anche l'intestazione dello script è rimasta quella originale.
        Assert.Equal("Titolo", saved.Title);
        Assert.Equal("Hook", saved.Hook);
        Assert.Equal(now, saved.UpdatedAtUtc);

        var total = await ScalarAsync(
            connection,
            "SELECT COUNT(*) FROM Scenes WHERE ScriptId = $id;",
            ("$id", script.Id));

        Assert.Equal(3L, total);
    }

    [Fact]
    public async Task FindBySourceJobAsync_ShouldReturnScriptOfThatJobOrNull()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var store = new ScriptStore(db);

        var generated = new Script(idea.Id, "Generato", string.Empty, DateTime.UtcNow, sourceJobId: 5);
        await store.AddAsync(generated);

        await using var secondDb = CreateSecondDb(connection);
        var found = await new ScriptStore(secondDb).FindBySourceJobAsync(5);

        Assert.NotNull(found);
        Assert.Equal(generated.Id, found.Id);
        Assert.Equal(5, found.SourceJobId);
        Assert.Null(await new ScriptStore(secondDb).FindBySourceJobAsync(6));
    }

    [Fact]
    public async Task AddAsync_ShouldAllowManyScriptsWithoutSourceJob()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var store = new ScriptStore(db);

        await store.AddAsync(new Script(idea.Id, "Manuale 1", string.Empty, DateTime.UtcNow));
        await store.AddAsync(new Script(idea.Id, "Manuale 2", string.Empty, DateTime.UtcNow));

        Assert.Equal(2, (await store.ListByIdeaAsync(idea.Id)).Count);
    }

    [Fact]
    public async Task AddAsync_ShouldRejectSecondScriptForSameSourceJob()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var idea = await AddIdeaAsync(db);
        var store = new ScriptStore(db);

        await store.AddAsync(new Script(idea.Id, "Primo", string.Empty, DateTime.UtcNow, sourceJobId: 5));

        await Assert.ThrowsAsync<DbUpdateException>(
            () => store.AddAsync(new Script(idea.Id, "Secondo", string.Empty, DateTime.UtcNow, sourceJobId: 5)));
    }
}