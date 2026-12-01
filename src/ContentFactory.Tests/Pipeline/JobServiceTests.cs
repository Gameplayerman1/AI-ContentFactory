using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Pipeline;

public class JobServiceTests
{
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeJobStore _jobs = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly FakeChannelStore _channels = new();
    private readonly FakeGenerationFormatStore _formats = new();
    private readonly JobService _service;
    private readonly Channel _channel;

    public JobServiceTests()
    {
        _service = new JobService(_jobs, _ideas, new FakeScriptStore(), _channels, _formats, _time);
        _channel = _channels.AddChannel(); // Id 1: è il canale delle idee di test.
    }

    // ---- Formato del canale ----

    [Fact]
    public async Task Enqueue_ChannelWithoutFormat_UsesDefaultAndCreatesJob()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var job = await _service.EnqueueGenerateScriptAsync(idea.Id);

        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_ChannelWithActiveFormat_CreatesJob()
    {
        var format = await AddFormatAsync(isActive: true);
        SetChannelFormat(format.Id);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        await _service.EnqueueGenerateScriptAsync(idea.Id);

        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_ChannelFormatNotFound_ThrowsAndCreatesNoJob()
    {
        SetChannelFormat(999);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Contains("999", ex.Message);
        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_ChannelFormatInactive_ThrowsAndCreatesNoJob()
    {
        var format = await AddFormatAsync(isActive: false);
        SetChannelFormat(format.Id);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Contains(format.Name, ex.Message);
        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_FormatReactivated_IsAllowedAgain()
    {
        var format = await AddFormatAsync(isActive: false);
        SetChannelFormat(format.Id);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        await Assert.ThrowsAsync<JobValidationException>(() => _service.EnqueueGenerateScriptAsync(idea.Id));

        format.SetActive(true, _time.Now);
        await _service.EnqueueGenerateScriptAsync(idea.Id);

        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_UnknownChannel_ThrowsKeyNotFoundAndCreatesNoJob()
    {
        var idea = new Idea(999, "Idea", string.Empty, _time.Now);
        idea.SetStatus(IdeaStatus.Approved, _time.Now);
        await _ideas.AddAsync(idea);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_IdeaNotApprovedWithUnusableFormat_ReportsApprovalFirst()
    {
        SetChannelFormat(999);
        var idea = await AddIdeaAsync(IdeaStatus.New);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(nameof(PipelineJob.TargetId), ex.Field);
    }

    [Fact]
    public async Task Enqueue_UnusableFormatWithActiveJob_ReportsFormatError()
    {
        // Il formato viene verificato prima del controllo sul job già in coda.
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(idea.Id);
        SetChannelFormat(999);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(1, _jobs.Count);
    }

    // ---- Enqueue ----

    [Fact]
    public async Task Enqueue_ApprovedIdea_CreatesPendingJob()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var job = await _service.EnqueueGenerateScriptAsync(idea.Id);

        Assert.True(job.Id > 0);
        Assert.Equal(JobType.GenerateScript, job.Type);
        Assert.Equal(idea.Id, job.TargetId);
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(0, job.Attempts);
        Assert.Null(job.ResultId);
        Assert.Null(job.Error);
        Assert.Equal(_time.Now, job.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, job.CreatedAtUtc.Kind);
        Assert.Null(job.StartedAtUtc);
        Assert.Null(job.FinishedAtUtc);
        Assert.False(job.IsFinished);
    }

    [Fact]
    public async Task Enqueue_UnknownIdea_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.EnqueueGenerateScriptAsync(999));

        Assert.Equal(0, _jobs.Count);
    }

    [Theory]
    [InlineData(IdeaStatus.New)]
    [InlineData(IdeaStatus.Rejected)]
    [InlineData(IdeaStatus.Used)]
    public async Task Enqueue_IdeaNotApproved_Throws(IdeaStatus status)
    {
        var idea = await AddIdeaAsync(status);

        var ex = await Assert.ThrowsAsync<JobValidationException>(
            () => _service.EnqueueGenerateScriptAsync(idea.Id));

        Assert.Equal(nameof(PipelineJob.TargetId), ex.Field);
        Assert.Equal(0, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_WhilePendingOrRunning_Throws()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(idea.Id);

        await Assert.ThrowsAsync<JobValidationException>(() => _service.EnqueueGenerateScriptAsync(idea.Id));

        await _service.TakeNextAsync();

        await Assert.ThrowsAsync<JobValidationException>(() => _service.EnqueueGenerateScriptAsync(idea.Id));
        Assert.Equal(1, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_AfterJobFinished_IsAllowed()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(idea.Id);
        var running = await _service.TakeNextAsync();
        await _service.MarkFailedAsync(running!, "Errore");

        var second = await _service.EnqueueGenerateScriptAsync(idea.Id);

        Assert.Equal(JobStatus.Pending, second.Status);
        Assert.Equal(2, _jobs.Count);
    }

    [Fact]
    public async Task Enqueue_DifferentIdeas_AreIndependent()
    {
        var first = await AddIdeaAsync(IdeaStatus.Approved);
        var second = await AddIdeaAsync(IdeaStatus.Approved);

        await _service.EnqueueGenerateScriptAsync(first.Id);
        await _service.EnqueueGenerateScriptAsync(second.Id);

        Assert.Equal(2, _jobs.Count);
    }

    // ---- TakeNext ----

    [Fact]
    public async Task TakeNext_EmptyQueue_ReturnsNull()
    {
        Assert.Null(await _service.TakeNextAsync());
        Assert.Equal(0, _jobs.UpdateCalls);
    }

    [Fact]
    public async Task TakeNext_MovesOldestPendingToRunning()
    {
        var first = await AddIdeaAsync(IdeaStatus.Approved);
        var second = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(first.Id);
        _time.Advance(TimeSpan.FromMinutes(1));
        await _service.EnqueueGenerateScriptAsync(second.Id);
        _time.Advance(TimeSpan.FromMinutes(1));

        var job = await _service.TakeNextAsync();

        Assert.NotNull(job);
        Assert.Equal(first.Id, job.TargetId);
        Assert.Equal(JobStatus.Running, job.Status);
        Assert.Equal(1, job.Attempts);
        Assert.Equal(_time.Now, job.StartedAtUtc);
        Assert.Equal(1, _jobs.UpdateCalls);
    }

    [Fact]
    public async Task TakeNext_SkipsJobsAlreadyRunning()
    {
        var first = await AddIdeaAsync(IdeaStatus.Approved);
        var second = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(first.Id);
        await _service.EnqueueGenerateScriptAsync(second.Id);

        var a = await _service.TakeNextAsync();
        var b = await _service.TakeNextAsync();
        var c = await _service.TakeNextAsync();

        Assert.Equal(first.Id, a!.TargetId);
        Assert.Equal(second.Id, b!.TargetId);
        Assert.Null(c);
    }

    // ---- Transizioni ----

    [Fact]
    public async Task MarkSucceeded_SetsResultAndFinishDate()
    {
        var job = await EnqueueAndTakeAsync();
        _time.Advance(TimeSpan.FromSeconds(30));

        await _service.MarkSucceededAsync(job, 42);

        Assert.Equal(JobStatus.Succeeded, job.Status);
        Assert.Equal(42, job.ResultId);
        Assert.Null(job.Error);
        Assert.Equal(_time.Now, job.FinishedAtUtc);
        Assert.True(job.IsFinished);
    }

    [Fact]
    public async Task MarkFailed_SetsErrorAndFinishDate()
    {
        var job = await EnqueueAndTakeAsync();
        _time.Advance(TimeSpan.FromSeconds(30));

        await _service.MarkFailedAsync(job, "Ollama non raggiungibile");

        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal("Ollama non raggiungibile", job.Error);
        Assert.Null(job.ResultId);
        Assert.Equal(_time.Now, job.FinishedAtUtc);
        Assert.True(job.IsFinished);
    }

    [Fact]
    public async Task MarkFailed_TruncatesLongError()
    {
        var job = await EnqueueAndTakeAsync();

        await _service.MarkFailedAsync(job, new string('x', PipelineJob.ErrorMaxLength + 500));

        Assert.Equal(PipelineJob.ErrorMaxLength, job.Error!.Length);
    }

    [Fact]
    public async Task MarkFailed_BlankError_UsesDefaultMessage()
    {
        var job = await EnqueueAndTakeAsync();

        await _service.MarkFailedAsync(job, "  ");

        Assert.False(string.IsNullOrWhiteSpace(job.Error));
    }

    [Fact]
    public async Task MarkSucceeded_OnPendingJob_Throws()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        var job = await _service.EnqueueGenerateScriptAsync(idea.Id);
        var updatesBefore = _jobs.UpdateCalls;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.MarkSucceededAsync(job, 1));

        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(updatesBefore, _jobs.UpdateCalls);
    }

    [Fact]
    public async Task MarkFailed_OnFinishedJob_Throws()
    {
        var job = await EnqueueAndTakeAsync();
        await _service.MarkSucceededAsync(job, 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.MarkFailedAsync(job, "Errore"));

        Assert.Equal(JobStatus.Succeeded, job.Status);
    }

    // ---- Recupero ----

    [Fact]
    public async Task RecoverInterrupted_ResetsRunningJobsToPending_KeepingAttempts()
    {
        var job = await EnqueueAndTakeAsync();

        var recovered = await _service.RecoverInterruptedAsync();

        Assert.Equal(1, recovered);
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Null(job.StartedAtUtc);
        Assert.Equal(1, job.Attempts);

        var again = await _service.TakeNextAsync();
        Assert.Same(job, again);
        Assert.Equal(2, again!.Attempts);
    }

    [Fact]
    public async Task RecoverInterrupted_IgnoresPendingAndFinishedJobs()
    {
        var first = await AddIdeaAsync(IdeaStatus.Approved);
        var second = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(first.Id);
        var finished = await _service.TakeNextAsync();
        await _service.MarkSucceededAsync(finished!, 1);
        var pending = await _service.EnqueueGenerateScriptAsync(second.Id);

        var recovered = await _service.RecoverInterruptedAsync();

        Assert.Equal(0, recovered);
        Assert.Equal(JobStatus.Succeeded, finished!.Status);
        Assert.Equal(JobStatus.Pending, pending.Status);
    }

    // ---- Get / List ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        Assert.Null(await _service.GetAsync(999));
    }

    [Fact]
    public async Task ListRecent_ReturnsNewestFirstAndRespectsCount()
    {
        var first = await AddIdeaAsync(IdeaStatus.Approved);
        var second = await AddIdeaAsync(IdeaStatus.Approved);
        var third = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(first.Id);
        _time.Advance(TimeSpan.FromMinutes(1));
        await _service.EnqueueGenerateScriptAsync(second.Id);
        _time.Advance(TimeSpan.FromMinutes(1));
        await _service.EnqueueGenerateScriptAsync(third.Id);

        var list = await _service.ListRecentAsync(2);

        Assert.Equal(new[] { third.Id, second.Id }, list.Select(j => j.TargetId).ToArray());
    }

    // ---- Helper ----

    private async Task<Idea> AddIdeaAsync(IdeaStatus status)
    {
        var idea = new Idea(1, "Idea", string.Empty, _time.Now);
        if (status != IdeaStatus.New)
        {
            idea.SetStatus(status, _time.Now);
        }

        await _ideas.AddAsync(idea);
        return idea;
    }

    private async Task<GenerationFormat> AddFormatAsync(bool isActive)
    {
        var format = new GenerationFormat("Formato di test", 2, 3, 3, 10, 30, 0, string.Empty, _time.Now);
        if (!isActive)
        {
            format.SetActive(false, _time.Now);
        }

        await _formats.AddAsync(format);
        return format;
    }

    private void SetChannelFormat(int formatId)
        => _channel.SetEditorialContext(string.Empty, string.Empty, string.Empty, formatId, _time.Now);

    private async Task<PipelineJob> EnqueueAndTakeAsync()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        await _service.EnqueueGenerateScriptAsync(idea.Id);
        return (await _service.TakeNextAsync())!;
    }
}