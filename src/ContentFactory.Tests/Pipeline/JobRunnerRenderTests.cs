using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;
using ContentFactory.Infrastructure.Jobs;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Infrastructure.Video;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Pipeline;

public sealed class JobRunnerRenderTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly FakeVideoRenderer _renderer = new();
    private readonly VideoOptions _options;
    private readonly JobRunnerService _runner;
    private readonly string _outputDirectory;

    public JobRunnerRenderTests()
    {
        _outputDirectory = Path.Combine(Path.GetTempPath(), "cf-video-tests-" + Guid.NewGuid().ToString("N"));
        _options = new VideoOptions { OutputDirectory = _outputDirectory };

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
        services.AddSingleton<IVideoRenderer>(_renderer);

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

        if (Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessNext_RenderJob_CreatesVideoAndMarksSucceeded()
    {
        var (job, scriptId) = await SeedRenderJobAsync();

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(scriptId, saved.ResultId);
        Assert.Equal(1, _renderer.Calls);
        Assert.True(File.Exists(_options.OutputPathFor(job.Id)));
    }

    [Fact]
    public async Task ProcessNext_RendererFails_MarksFailedWithMessage()
    {
        var (job, _) = await SeedRenderJobAsync();
        _renderer.Failure = new VideoRenderException("FFmpeg non trovato");

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("FFmpeg non trovato", saved.Error);
        Assert.False(File.Exists(_options.OutputPathFor(job.Id)));
    }

    [Fact]
    public async Task ProcessNext_VideoAlreadyExists_DoesNotRenderAgain()
    {
        var (job, scriptId) = await SeedRenderJobAsync();
        Directory.CreateDirectory(_outputDirectory);
        File.WriteAllText(_options.OutputPathFor(job.Id), "video");

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(scriptId, saved.ResultId);
        Assert.Equal(0, _renderer.Calls);
    }

    [Fact]
    public async Task ProcessNext_ScriptNoLongerApproved_MarksFailedWithoutRendering()
    {
        var (job, scriptId) = await SeedRenderJobAsync();
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ScriptService>()
                .SetStatusAsync(scriptId, ScriptStatus.Rejected);
        }

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Equal(0, _renderer.Calls);
    }

    // ---- Helper ----

    private async Task<(PipelineJob Job, int ScriptId)> SeedRenderJobAsync()
    {
        using var scope = _provider.CreateScope();
        var sp = scope.ServiceProvider;

        var channel = await sp.GetRequiredService<ChannelService>()
            .CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it");

        var ideas = sp.GetRequiredService<IdeaService>();
        var idea = await ideas.CreateAsync(channel.Id, "Idea", "Descrizione");
        await ideas.SetStatusAsync(idea.Id, IdeaStatus.Approved);

        var scripts = sp.GetRequiredService<ScriptService>();
        var script = await scripts.CreateAsync(
            idea.Id, "Titolo", null, new[] { new SceneInput("Narrazione", "Visuale", 5) });
        await scripts.SetStatusAsync(script.Id, ScriptStatus.Approved);

        var job = await sp.GetRequiredService<JobService>().EnqueueRenderVideoAsync(script.Id);
        return (job, script.Id);
    }

    private async Task<PipelineJob> GetJobAsync(int id)
    {
        using var scope = _provider.CreateScope();
        var job = await scope.ServiceProvider.GetRequiredService<JobService>().GetAsync(id);
        return job ?? throw new InvalidOperationException($"Job {id} non trovato.");
    }
}