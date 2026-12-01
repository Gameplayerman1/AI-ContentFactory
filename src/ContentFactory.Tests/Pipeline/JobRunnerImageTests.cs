using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Images;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Infrastructure.Jobs;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Pipeline;

public sealed class JobRunnerImageTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly FakeImageGenerator _generator = new();
    private readonly ComfyUiOptions _options;
    private readonly JobRunnerService _runner;
    private readonly string _dir;

    public JobRunnerImageTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cf-image-tests-" + Guid.NewGuid().ToString("N"));
        _options = new ComfyUiOptions { ImagesDirectory = _dir };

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
        services.AddScoped<ChannelService>();
        services.AddScoped<IdeaService>();
        services.AddScoped<ScriptService>();
        services.AddScoped<JobService>();
        services.AddScoped<ScriptGenerationService>();
        services.AddSingleton<ITextGenerator>(new FakeTextGenerator());
        services.AddSingleton(_options);
        services.AddSingleton<IImageGenerator>(_generator);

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

        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessNext_GeneratesOneImagePerSceneWithPathsAndSeeds()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 3);

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(scriptId, saved.ResultId);
        Assert.Equal(3, _generator.Calls.Count);

        for (var i = 1; i <= 3; i++)
        {
            var call = _generator.Calls[i - 1];
            Assert.Equal($"Visuale {i}", call.Prompt);
            Assert.Equal((long)scriptId * 1000 + i, call.Seed);
            Assert.Equal(Path.Combine(_dir, $"script-{scriptId}", $"scene-{i}.png"), call.Path);
            Assert.True(File.Exists(call.Path));
        }
    }

    [Fact]
    public async Task ProcessNext_GeneratorFailsOnSecondScene_MarksFailedAndKeepsFirstImage()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 3);
        _generator.FailOnCall = 2;

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("ComfyUI non raggiungibile", saved.Error);
        Assert.Equal(2, _generator.Calls.Count);
        Assert.True(File.Exists(_options.OutputPathFor(scriptId, 1)));
        Assert.False(File.Exists(_options.OutputPathFor(scriptId, 2)));
    }

    [Fact]
    public async Task ProcessNext_ScriptNoLongerApproved_MarksFailedWithoutGenerating()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 1);
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ScriptService>()
                .SetStatusAsync(scriptId, ScriptStatus.Rejected);
        }

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Empty(_generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_RetryAfterFailure_RegeneratesViaNewJob()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 2);
        _generator.FailOnCall = 1;
        await _runner.ProcessNextAsync();
        Assert.Equal(JobStatus.Failed, (await GetJobAsync(job.Id)).Status);

        _generator.FailOnCall = null;
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<JobService>().EnqueueGenerateImagesAsync(scriptId);
        }

        Assert.True(await _runner.ProcessNextAsync());

        Assert.Equal(3, _generator.Calls.Count);
        Assert.True(File.Exists(_options.OutputPathFor(scriptId, 2)));
    }

    // ---- Helper ----

    private async Task<(PipelineJob Job, int ScriptId)> SeedJobAsync(int sceneCount)
    {
        using var scope = _provider.CreateScope();
        var sp = scope.ServiceProvider;

        var channel = await sp.GetRequiredService<ChannelService>()
            .CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it");

        var ideas = sp.GetRequiredService<IdeaService>();
        var idea = await ideas.CreateAsync(channel.Id, "Idea", "Descrizione");
        await ideas.SetStatusAsync(idea.Id, IdeaStatus.Approved);

        var scenes = Enumerable.Range(1, sceneCount)
            .Select(i => new SceneInput($"Narrazione {i}", $"Visuale {i}", 5))
            .ToList();

        var scripts = sp.GetRequiredService<ScriptService>();
        var script = await scripts.CreateAsync(idea.Id, "Titolo", null, scenes);
        await scripts.SetStatusAsync(script.Id, ScriptStatus.Approved);

        var job = await sp.GetRequiredService<JobService>().EnqueueGenerateImagesAsync(script.Id);
        return (job, script.Id);
    }

    private async Task<PipelineJob> GetJobAsync(int id)
    {
        using var scope = _provider.CreateScope();
        var job = await scope.ServiceProvider.GetRequiredService<JobService>().GetAsync(id);
        return job ?? throw new InvalidOperationException($"Job {id} non trovato.");
    }
}