using ContentFactory.Core.Pipeline;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Pipeline;

public class JobStoreTests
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

    // Le transizioni di stato passano dal service, come in produzione.
    private static JobService CreateService(ContentDbContext db)
                => new(
                    new JobStore(db), new IdeaStore(db), new ScriptStore(db),
                    new ChannelStore(db), new GenerationFormatStore(db), TimeProvider.System);

    private static PipelineJob NewJob(int targetId, DateTime? createdAt = null)
        => new(JobType.GenerateScript, targetId, createdAt ?? DateTime.UtcNow);

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task AddAsync_ShouldPersistJobLifecycleAndRoundTripUtcDates()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var service = CreateService(db);
        var now = DateTime.UtcNow;

        var job = NewJob(7, now);
        await store.AddAsync(job);

        var running = await service.TakeNextAsync();
        Assert.NotNull(running);
        await service.MarkSucceededAsync(running, 42);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new JobStore(secondDb).GetByIdAsync(job.Id);

        Assert.NotNull(saved);
        Assert.Equal(JobType.GenerateScript, saved.Type);
        Assert.Equal(7, saved.TargetId);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(42, saved.ResultId);
        Assert.Equal(1, saved.Attempts);
        Assert.Null(saved.Error);
        Assert.Equal(now, saved.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
        Assert.NotNull(saved.StartedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.StartedAtUtc.Value.Kind);
        Assert.NotNull(saved.FinishedAtUtc);
        Assert.Equal(DateTimeKind.Utc, saved.FinishedAtUtc.Value.Kind);
    }

    [Fact]
    public async Task AddAsync_ShouldStoreTypeAndStatusAsText()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        await new JobStore(db).AddAsync(NewJob(1));

        var result = await ScalarAsync(
            connection,
            "SELECT typeof(Type) || ':' || Type || ':' || typeof(Status) || ':' || Status FROM PipelineJobs;");

        Assert.Equal("text:GenerateScript:text:Pending", result);
    }

    [Fact]
    public async Task TakeNextPendingAsync_ShouldReturnOldestPendingTrackedOrNull()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        Assert.Null(await store.TakeNextPendingAsync());

        var t0 = DateTime.UtcNow;
        await store.AddAsync(NewJob(1, t0.AddMinutes(1)));
        await store.AddAsync(NewJob(2, t0));

        var next = await store.TakeNextPendingAsync();

        Assert.NotNull(next);
        Assert.Equal(2, next.TargetId);
        Assert.Equal(EntityState.Unchanged, db.Entry(next).State);
    }

    [Fact]
    public async Task TakeNextPendingAsync_ShouldIgnoreRunningJobs()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        await store.AddAsync(NewJob(1));
        await CreateService(db).TakeNextAsync();

        Assert.Null(await store.TakeNextPendingAsync());
    }

    [Fact]
    public async Task ListRunningAsync_ShouldReturnOnlyRunningJobs()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var t0 = DateTime.UtcNow;
        await store.AddAsync(NewJob(1, t0));
        await store.AddAsync(NewJob(2, t0.AddMinutes(1)));
        await CreateService(db).TakeNextAsync();

        var running = await store.ListRunningAsync();

        var single = Assert.Single(running);
        Assert.Equal(1, single.TargetId);
    }

    [Fact]
    public async Task HasActiveAsync_ShouldBeTrueOnlyForPendingOrRunningOnSameTarget()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var service = CreateService(db);

        await store.AddAsync(NewJob(1));
        Assert.True(await store.HasActiveAsync(JobType.GenerateScript, 1));
        Assert.False(await store.HasActiveAsync(JobType.GenerateScript, 2));

        var running = await service.TakeNextAsync();
        Assert.True(await store.HasActiveAsync(JobType.GenerateScript, 1));

        await service.MarkFailedAsync(running!, "Errore");
        Assert.False(await store.HasActiveAsync(JobType.GenerateScript, 1));
    }

    [Fact]
    public async Task ListRecentAsync_ShouldOrderNewestFirstAndRespectCount()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var t0 = DateTime.UtcNow;
        await store.AddAsync(NewJob(1, t0));
        await store.AddAsync(NewJob(2, t0.AddMinutes(1)));
        await store.AddAsync(NewJob(3, t0.AddMinutes(2)));

        var list = await store.ListRecentAsync(2);

        Assert.Equal(new[] { 3, 2 }, list.Select(j => j.TargetId).ToArray());
    }

    [Fact]
    public async Task AddAsync_ShouldRejectSecondActiveJobForSameTargetAndAllowAfterFinish()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var service = CreateService(db);

        await store.AddAsync(NewJob(1));

        var ex = await Assert.ThrowsAsync<JobValidationException>(() => store.AddAsync(NewJob(1)));
        Assert.Equal(nameof(PipelineJob.TargetId), ex.Field);

        // Il contesto resta utilizzabile e il job duplicato non è stato salvato.
        Assert.Single(await store.ListRecentAsync(10));

        // Anche con il primo job Running la regola vale.
        var running = await service.TakeNextAsync();
        await Assert.ThrowsAsync<JobValidationException>(() => store.AddAsync(NewJob(1)));

        // Dopo la fine del job se ne può accodare un altro.
        await service.MarkFailedAsync(running!, "Errore");
        await store.AddAsync(NewJob(1));

        Assert.Equal(2, (await store.ListRecentAsync(10)).Count);
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistRecoveryToPending()
    {
        var (connection, db) = await CreateDatabaseAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var store = new JobStore(db);
        var service = CreateService(db);

        var job = NewJob(1);
        await store.AddAsync(job);
        await service.TakeNextAsync();

        var recovered = await service.RecoverInterruptedAsync();
        Assert.Equal(1, recovered);

        await using var secondDb = CreateSecondDb(connection);
        var saved = await new JobStore(secondDb).GetByIdAsync(job.Id);

        Assert.NotNull(saved);
        Assert.Equal(JobStatus.Pending, saved.Status);
        Assert.Null(saved.StartedAtUtc);
        Assert.Equal(1, saved.Attempts);
    }
}