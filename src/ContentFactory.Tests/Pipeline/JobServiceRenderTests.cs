using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Pipeline;

public class JobServiceRenderTests
{
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeScriptStore _scripts = new();
    private readonly FakeJobStore _jobs = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly JobService _service;

    public JobServiceRenderTests()
    {
        _service = new JobService(_jobs, _ideas, _scripts, _time);
    }

    [Fact]
    public async Task EnqueueRender_ApprovedScriptWithScenes_CreatesPendingRenderJob()
    {
        var script = await AddScriptAsync(ScriptStatus.Approved, sceneCount: 2);

        var job = await _service.EnqueueRenderVideoAsync(script.Id);

        Assert.True(job.Id > 0);
        Assert.Equal(JobType.RenderVideo, job.Type);
        Assert.Equal(script.Id, job.TargetId);
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Null(job.ResultId);
        Assert.Equal(_time.Now, job.CreatedAtUtc);
        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task EnqueueRender_UnknownScript_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.EnqueueRenderVideoAsync(999));

        Assert.Equal(0, _jobs.Count);
    }

    [Theory]
    [InlineData(ScriptStatus.Draft)]
    [InlineData(ScriptStatus.Rejected)]
    public async Task EnqueueRender_ScriptNotApproved_Throws(ScriptStatus status)
    {
        var script = await AddScriptAsync(status, sceneCount: 1);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueRenderVideoAsync(script.Id));

        Assert.Equal(nameof(PipelineJob.TargetId), ex.Field);
        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task EnqueueRender_ApprovedScriptWithoutScenes_Throws()
    {
        var script = await AddScriptAsync(ScriptStatus.Approved, sceneCount: 0);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueRenderVideoAsync(script.Id));

        Assert.Equal(nameof(PipelineJob.TargetId), ex.Field);
        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task EnqueueRender_WhilePendingOrRunning_Throws()
    {
        var script = await AddScriptAsync(ScriptStatus.Approved, sceneCount: 1);
        await _service.EnqueueRenderVideoAsync(script.Id);

        await Assert.ThrowsAsync<JobValidationException>(() => _service.EnqueueRenderVideoAsync(script.Id));

        await _service.TakeNextAsync();

        await Assert.ThrowsAsync<JobValidationException>(() => _service.EnqueueRenderVideoAsync(script.Id));
        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task EnqueueRender_AfterJobFinished_IsAllowed()
    {
        var script = await AddScriptAsync(ScriptStatus.Approved, sceneCount: 1);
        await _service.EnqueueRenderVideoAsync(script.Id);
        var running = await _service.TakeNextAsync();
        await _service.MarkFailedAsync(running!, "Errore");

        var second = await _service.EnqueueRenderVideoAsync(script.Id);

        Assert.Equal(JobStatus.Pending, second.Status);
        Assert.Equal(2, _jobs.Count);
    }

    [Fact]
    public async Task EnqueueRender_IsIndependentFromGenerateScriptJobWithSameTargetId()
    {
        // Idea e script hanno entrambi Id 1: il tipo di job li distingue.
        var idea = new Idea(1, "Idea", string.Empty, _time.Now);
        idea.SetStatus(IdeaStatus.Approved, _time.Now);
        await _ideas.AddAsync(idea);
        var script = await AddScriptAsync(ScriptStatus.Approved, sceneCount: 1);
        Assert.Equal(idea.Id, script.Id);

        await _service.EnqueueGenerateScriptAsync(idea.Id);
        var render = await _service.EnqueueRenderVideoAsync(script.Id);

        Assert.Equal(JobType.RenderVideo, render.Type);
        Assert.Equal(2, _jobs.Count);
    }

    // ---- Helper ----

    private async Task<Script> AddScriptAsync(ScriptStatus status, int sceneCount)
    {
        var script = new Script(1, "Titolo", string.Empty, _time.Now);

        if (sceneCount > 0)
        {
            script.ReplaceScenes(
                Enumerable.Range(1, sceneCount)
                    .Select(i => new SceneInput($"Narrazione {i}", $"Visuale {i}", 5))
                    .ToList(),
                _time.Now);
        }

        if (status != ScriptStatus.Draft)
        {
            script.SetStatus(status, _time.Now);
        }

        await _scripts.AddAsync(script);
        return script;
    }
}