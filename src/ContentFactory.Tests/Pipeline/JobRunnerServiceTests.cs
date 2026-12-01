using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Jobs;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Pipeline;

public sealed class JobRunnerServiceTests : IDisposable
{
    private const string ValidJson = """
        {
          "title": "Titolo generato",
          "hook": "Hook generato",
          "scenes": [
            { "narration": "Narrazione 1", "visualDescription": "Visuale 1", "estimatedDurationSeconds": 5 },
            { "narration": "Narrazione 2", "visualDescription": "Visuale 2", "estimatedDurationSeconds": 8 },
            { "narration": "Narrazione 3", "visualDescription": "Visuale 3", "estimatedDurationSeconds": 5 },
            { "narration": "Narrazione 4", "visualDescription": "Visuale 4", "estimatedDurationSeconds": 6 },
            { "narration": "Narrazione 5", "visualDescription": "Visuale 5", "estimatedDurationSeconds": 7 }
          ]
        }
        """;

    // Una sola scena: non conforme al formato predefinito (5-8 scene), valida per un formato da 1 scena.
    private const string OneSceneJson = """
        {
          "title": "Titolo generato",
          "hook": "Hook generato",
          "scenes": [
            { "narration": "Narrazione 1", "visualDescription": "Visuale 1", "estimatedDurationSeconds": 5 }
          ]
        }
        """;

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly FakeTextGenerator _generator = new();
    private readonly JobRunnerService _runner;

    public JobRunnerServiceTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<ContentDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<IChannelStore, ChannelStore>();
        services.AddScoped<IIdeaStore, IdeaStore>();
        services.AddScoped<IScriptStore, ScriptStore>();
        services.AddScoped<IJobStore, JobStore>();
        services.AddScoped<IGenerationFormatStore, GenerationFormatStore>();
        services.AddScoped<GenerationFormatService>();
        services.AddScoped<ChannelService>();
        services.AddScoped<IdeaService>();
        services.AddScoped<ScriptService>();
        services.AddScoped<JobService>();
        services.AddScoped<ScriptGenerationService>();
        services.AddSingleton<ITextGenerator>(_generator);

        _provider = services.BuildServiceProvider();

        using (var scope = _provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ContentDbContext>().Database.EnsureCreated();
        }

        _runner = new JobRunnerService(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<JobRunnerService>.Instance);
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task ProcessNext_EmptyQueue_ReturnsFalse()
    {
        Assert.False(await _runner.ProcessNextAsync());
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_Success_SavesScriptLinkedToJobAndMarksSucceeded()
    {
        var job = await SeedJobAsync();
        _generator.Response = ValidJson;

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.NotNull(saved.ResultId);
        Assert.Equal(1, saved.Attempts);

        using var scope = _provider.CreateScope();
        var script = await scope.ServiceProvider.GetRequiredService<ScriptService>().GetAsync(saved.ResultId.Value);

        Assert.NotNull(script);
        Assert.Equal("Titolo generato", script.Title);
        Assert.Equal(job.Id, script.SourceJobId);
        Assert.Equal(job.TargetId, script.IdeaId);
        Assert.Equal(ScriptStatus.Draft, script.Status);
        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_FirstAttemptInvalidSecondValid_RetriesAndSavesSingleScriptLinkedToJob()
    {
        var job = await SeedJobAsync();
        _generator.Enqueue(OneSceneJson);
        _generator.Enqueue(ValidJson);

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(2, _generator.Calls);

        var listed = Assert.Single(await ListScriptsAsync(job.TargetId));
        Assert.Equal(saved.ResultId, listed.Id);

        var script = await GetScriptAsync(listed.Id);
        Assert.Equal(job.Id, script.SourceJobId);
        Assert.Equal(5, script.Scenes.Count);
    }

    [Fact]
    public async Task ProcessNext_FormatDeactivatedAfterEnqueue_MarksFailedWithoutCallingGenerator()
    {
        // Un formato inesistente non è rappresentabile su SQLite (la chiave esterna lo impedisce): qui si verifica l'inattivo.
        // Il formato è attivo all'accodamento e viene disattivato prima dell'esecuzione: il runner deve rifiutarlo.
        int formatId;
        using (var scope = _provider.CreateScope())
        {
            var formats = scope.ServiceProvider.GetRequiredService<GenerationFormatService>();
            formatId = (await formats.CreateAsync("Disattivato", 1, 1, 3, 10, 30, 0, null)).Id;
        }

        var job = await SeedJobAsync(defaultFormatId: formatId);

        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GenerationFormatService>().SetActiveAsync(formatId, false);
        }

        _generator.Response = ValidJson;

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.StartsWith("Formato di generazione non utilizzabile:", saved.Error);
        Assert.Contains("Disattivato", saved.Error);
        Assert.DoesNotContain("Script generato non valido", saved.Error);
        Assert.Null(saved.ResultId);
        Assert.Equal(0, _generator.Calls);
        Assert.Empty(await ListScriptsAsync(job.TargetId));
    }

    [Fact]
    public async Task Enqueue_ChannelFormatInactive_IsRejectedAndNoJobIsQueued()
    {
        int ideaId;
        using (var scope = _provider.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var formats = sp.GetRequiredService<GenerationFormatService>();
            var format = await formats.CreateAsync("Disattivato", 1, 1, 3, 10, 30, 0, null);
            await formats.SetActiveAsync(format.Id, false);

            var channels = sp.GetRequiredService<ChannelService>();
            var channel = await channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it");
            await channels.SetEditorialContextAsync(channel.Id, null, null, null, format.Id);

            var ideas = sp.GetRequiredService<IdeaService>();
            var idea = await ideas.CreateAsync(channel.Id, "Idea", "Descrizione");
            await ideas.SetStatusAsync(idea.Id, IdeaStatus.Approved);
            ideaId = idea.Id;
        }

        using (var scope = _provider.CreateScope())
        {
            var ex = await Assert.ThrowsAsync<JobValidationException>(
                () => scope.ServiceProvider.GetRequiredService<JobService>().EnqueueGenerateScriptAsync(ideaId));

            Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        }

        Assert.False(await _runner.ProcessNextAsync()); // la coda è vuota
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_ChannelFormatDefined_UsesItForGeneration()
    {
        // Formato con 1-1 scene: la risposta con una sola scena è valida solo con questo formato.
        int formatId;
        using (var scope = _provider.CreateScope())
        {
            var format = await scope.ServiceProvider.GetRequiredService<GenerationFormatService>()
                .CreateAsync("Una scena", 1, 1, 3, 10, 30, 0, null);
            formatId = format.Id;
        }

        var job = await SeedJobAsync(defaultFormatId: formatId);
        _generator.Response = OneSceneJson;

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(1, _generator.Calls);
        Assert.NotNull(saved.ResultId);
        var script = await GetScriptAsync(saved.ResultId.Value);
        Assert.Single(script.Scenes);
    }

    [Fact]
    public async Task ProcessNext_GeneratorFails_MarksFailedWithMessageAndSavesNothing()
    {
        var job = await SeedJobAsync();
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("Ollama non raggiungibile", saved.Error);
        Assert.Null(saved.ResultId);
        Assert.Empty(await ListScriptsAsync(job.TargetId));
    }

    [Fact]
    public async Task ProcessNext_InvalidGeneratedScript_MarksFailedAndSavesNothing()
    {
        var job = await SeedJobAsync();
        _generator.Response = """{ "title": "T", "hook": "H", "scenes": [] }""";

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("Scenes", saved.Error);
        Assert.Empty(await ListScriptsAsync(job.TargetId));
    }

    [Fact]
    public async Task ProcessNext_ScriptAlreadySavedForJob_DoesNotRegenerate()
    {
        // Simula l'interruzione dopo il salvataggio dello script e prima di Succeeded.
        var job = await SeedJobAsync();
        int existingScriptId;
        using (var scope = _provider.CreateScope())
        {
            var scripts = scope.ServiceProvider.GetRequiredService<ScriptService>();
            var existing = await scripts.CreateAsync(
                job.TargetId, "Già salvato", null,
                new[] { new SceneInput("N", "V", 5) },
                sourceJobId: job.Id);
            existingScriptId = existing.Id;
        }

        Assert.True(await _runner.ProcessNextAsync());

        Assert.Equal(0, _generator.Calls);
        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(existingScriptId, saved.ResultId);
        Assert.Single(await ListScriptsAsync(job.TargetId));
    }

    [Fact]
    public async Task Recover_ResetsRunningJobAndItIsThenProcessedOnce()
    {
        var job = await SeedJobAsync();
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<JobService>().TakeNextAsync();
        }

        Assert.Equal(JobStatus.Running, (await GetJobAsync(job.Id)).Status);

        Assert.Equal(1, await _runner.RecoverAsync());
        Assert.Equal(JobStatus.Pending, (await GetJobAsync(job.Id)).Status);

        _generator.Response = ValidJson;
        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(2, saved.Attempts);
        Assert.Single(await ListScriptsAsync(job.TargetId));
    }

    // ---- Helper ----

    private async Task<PipelineJob> SeedJobAsync(int? defaultFormatId = null)
    {
        using var scope = _provider.CreateScope();
        var sp = scope.ServiceProvider;

        var channels = sp.GetRequiredService<ChannelService>();
        var channel = await channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it");

        if (defaultFormatId is not null)
        {
            await channels.SetEditorialContextAsync(channel.Id, null, null, null, defaultFormatId);
        }

        var ideas = sp.GetRequiredService<IdeaService>();
        var idea = await ideas.CreateAsync(channel.Id, "Idea", "Descrizione");
        await ideas.SetStatusAsync(idea.Id, IdeaStatus.Approved);

        return await sp.GetRequiredService<JobService>().EnqueueGenerateScriptAsync(idea.Id);
    }

    private async Task<PipelineJob> GetJobAsync(int id)
    {
        using var scope = _provider.CreateScope();
        var job = await scope.ServiceProvider.GetRequiredService<JobService>().GetAsync(id);
        return job ?? throw new InvalidOperationException($"Job {id} non trovato.");
    }

    private async Task<Script> GetScriptAsync(int id)
    {
        using var scope = _provider.CreateScope();
        var script = await scope.ServiceProvider.GetRequiredService<ScriptService>().GetAsync(id);
        return script ?? throw new InvalidOperationException($"Script {id} non trovato.");
    }

    private async Task<IReadOnlyList<Script>> ListScriptsAsync(int ideaId)
    {
        using var scope = _provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ScriptService>().ListByIdeaAsync(ideaId);
    }
}