using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

public class ScriptServiceTests : IAsyncLifetime
{
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeScriptStore _scripts = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ScriptService _service;
    private Idea _idea = null!;

    public ScriptServiceTests()
    {
        _service = new ScriptService(_scripts, _ideas, _time);
    }

    public async Task InitializeAsync()
    {
        _idea = await AddIdeaAsync(IdeaStatus.Approved);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ---- Create ----

    [Fact]
    public async Task Create_ValidData_SetsDraftTrimmedFieldsAndUtcDates()
    {
        var script = await _service.CreateAsync(_idea.Id, "  Titolo  ", "  Hook  ");

        Assert.True(script.Id > 0);
        Assert.Equal(_idea.Id, script.IdeaId);
        Assert.Equal("Titolo", script.Title);
        Assert.Equal("Hook", script.Hook);
        Assert.Equal(ScriptStatus.Draft, script.Status);
        Assert.Equal(_time.Now, script.CreatedAtUtc);
        Assert.Equal(_time.Now, script.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, script.CreatedAtUtc.Kind);
        Assert.Empty(script.Scenes);
    }

    [Fact]
    public async Task Create_NullHook_SavesEmptyString()
    {
        var script = await _service.CreateAsync(_idea.Id, "Titolo", null);

        Assert.Equal(string.Empty, script.Hook);
    }

    [Fact]
    public async Task Create_WithScenes_NumbersScenesFromOne()
    {
        var script = await _service.CreateAsync(_idea.Id, "Titolo", null, Scenes(3));

        Assert.Equal(new[] { 1, 2, 3 }, script.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal("Narrazione 2", script.Scenes[1].Narration);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyTitle_Throws(string? title)
    {
        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.CreateAsync(_idea.Id, title, null));

        Assert.Equal(nameof(Script.Title), ex.Field);
    }

    [Fact]
    public async Task Create_TitleTooLong_Throws()
    {
        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.CreateAsync(_idea.Id, new string('a', Script.TitleMaxLength + 1), null));

        Assert.Equal(nameof(Script.Title), ex.Field);
    }

    [Fact]
    public async Task Create_HookTooLong_Throws()
    {
        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.CreateAsync(_idea.Id, "Titolo", new string('a', Script.HookMaxLength + 1)));

        Assert.Equal(nameof(Script.Hook), ex.Field);
    }

    [Fact]
    public async Task Create_UnknownIdea_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(999, "Titolo", null));
    }

    [Theory]
    [InlineData(IdeaStatus.New)]
    [InlineData(IdeaStatus.Rejected)]
    [InlineData(IdeaStatus.Used)]
    public async Task Create_IdeaNotApproved_Throws(IdeaStatus status)
    {
        var idea = await AddIdeaAsync(status);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.CreateAsync(idea.Id, "Titolo", null));

        Assert.Equal(nameof(Script.IdeaId), ex.Field);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Create_InvalidScene_DoesNotSaveScript()
    {
        var scenes = new[] { new SceneInput("Narrazione", " ", 5) };

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.CreateAsync(_idea.Id, "Titolo", null, scenes));

        Assert.Equal("Scenes[0].VisualDescription", ex.Field);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- Get / ListByIdea ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        Assert.Null(await _service.GetAsync(999));
    }

    [Fact]
    public async Task ListByIdea_ReturnsOnlyScriptsOfThatIdea()
    {
        var other = await AddIdeaAsync(IdeaStatus.Approved);
        var mine = await _service.CreateAsync(_idea.Id, "Mio", null);
        await _service.CreateAsync(other.Id, "Non mio", null);

        var list = await _service.ListByIdeaAsync(_idea.Id);

        Assert.Equal(mine.Id, Assert.Single(list).Id);
    }

    [Fact]
    public async Task ListByIdea_UnknownIdea_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ListByIdeaAsync(999));
    }

    // ---- Update ----

    [Fact]
    public async Task Update_ChangesTitleAndHook_KeepsIdeaStatusAndScenes()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft, sceneCount: 2);
        _time.Advance(TimeSpan.FromMinutes(5));
        var updatesBefore = _scripts.UpdateCalls;

        var updated = await _service.UpdateAsync(script.Id, "  Nuovo ", null);

        Assert.Equal("Nuovo", updated.Title);
        Assert.Equal(string.Empty, updated.Hook);
        Assert.Equal(_idea.Id, updated.IdeaId);
        Assert.Equal(ScriptStatus.Draft, updated.Status);
        Assert.Equal(2, updated.Scenes.Count);
        Assert.Equal(_time.Now, updated.UpdatedAtUtc);
        Assert.Equal(updatesBefore + 1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Update_InvalidTitle_ThrowsAndDoesNotSave()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft);
        var updatesBefore = _scripts.UpdateCalls;

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.UpdateAsync(script.Id, " ", null));

        Assert.Equal(nameof(Script.Title), ex.Field);
        Assert.Equal(updatesBefore, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Update_ApprovedScript_Throws()
    {
        var script = await CreateScriptAsync(ScriptStatus.Approved);
        var updatesBefore = _scripts.UpdateCalls;

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.UpdateAsync(script.Id, "Nuovo", null));

        Assert.Equal(nameof(Script.Status), ex.Field);
        Assert.Equal(updatesBefore, _scripts.UpdateCalls);
        Assert.Equal("Titolo", script.Title);
    }

    [Fact]
    public async Task Update_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateAsync(999, "Titolo", null));
    }

    // ---- ReplaceScenes ----

    [Fact]
    public async Task ReplaceScenes_ReplacesAllScenesTrimsAndRenumbers()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft, sceneCount: 3);
        _time.Advance(TimeSpan.FromMinutes(5));
        var updatesBefore = _scripts.UpdateCalls;

        var result = await _service.ReplaceScenesAsync(script.Id, new[]
        {
            new SceneInput("  N1 ", " V1 ", 10),
            new SceneInput("N2", "V2", 20)
        });

        Assert.Equal(2, result.Scenes.Count);
        Assert.Equal(new[] { 1, 2 }, result.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal("N1", result.Scenes[0].Narration);
        Assert.Equal("V1", result.Scenes[0].VisualDescription);
        Assert.Equal(20, result.Scenes[1].EstimatedDurationSeconds);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
        Assert.Equal(updatesBefore + 1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task ReplaceScenes_EmptyList_Throws()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft, sceneCount: 2);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.ReplaceScenesAsync(script.Id, Array.Empty<SceneInput>()));

        Assert.Equal("Scenes", ex.Field);
        Assert.Equal(2, script.Scenes.Count);
    }

    [Fact]
    public async Task ReplaceScenes_AtMaxScenes_SucceedsAndAboveThrows()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft);

        var result = await _service.ReplaceScenesAsync(script.Id, Scenes(Script.MaxScenes));
        Assert.Equal(Script.MaxScenes, result.Scenes.Count);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.ReplaceScenesAsync(script.Id, Scenes(Script.MaxScenes + 1)));
        Assert.Equal("Scenes", ex.Field);
    }

    [Fact]
    public async Task ReplaceScenes_BlankNarration_ThrowsWithIndexedFieldAndDoesNotSave()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft, sceneCount: 2);
        var updatesBefore = _scripts.UpdateCalls;

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.ReplaceScenesAsync(script.Id, new[]
            {
                new SceneInput("Valida", "Valida", 5),
                new SceneInput("  ", "Valida", 5)
            }));

        Assert.Equal("Scenes[1].Narration", ex.Field);
        Assert.Equal(updatesBefore, _scripts.UpdateCalls);
        Assert.Equal(2, script.Scenes.Count);
        Assert.Equal("Narrazione 1", script.Scenes[0].Narration);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    public async Task ReplaceScenes_DurationOutOfRange_Throws(int seconds)
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.ReplaceScenesAsync(script.Id, new[] { new SceneInput("N", "V", seconds) }));

        Assert.Equal("Scenes[0].EstimatedDurationSeconds", ex.Field);
    }

    [Fact]
    public async Task ReplaceScenes_ApprovedScript_Throws()
    {
        var script = await CreateScriptAsync(ScriptStatus.Approved);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.ReplaceScenesAsync(script.Id, Scenes(2)));

        Assert.Equal(nameof(Script.Status), ex.Field);
        Assert.Single(script.Scenes);
    }

    [Fact]
    public async Task ReplaceScenes_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReplaceScenesAsync(999, Scenes(1)));
    }

    // ---- SetStatus ----

    [Theory]
    [InlineData(ScriptStatus.Draft, ScriptStatus.Approved)]
    [InlineData(ScriptStatus.Draft, ScriptStatus.Rejected)]
    [InlineData(ScriptStatus.Approved, ScriptStatus.Draft)]
    [InlineData(ScriptStatus.Approved, ScriptStatus.Rejected)]
    [InlineData(ScriptStatus.Rejected, ScriptStatus.Draft)]
    [InlineData(ScriptStatus.Rejected, ScriptStatus.Approved)]
    public async Task SetStatus_AllowedTransition_ChangesStatusAndUpdatesDate(ScriptStatus from, ScriptStatus to)
    {
        var script = await CreateScriptAsync(from);
        _time.Advance(TimeSpan.FromMinutes(5));
        var updatesBefore = _scripts.UpdateCalls;

        var result = await _service.SetStatusAsync(script.Id, to);

        Assert.Equal(to, result.Status);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
        Assert.Equal(updatesBefore + 1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task SetStatus_ApproveWithoutScenes_Throws()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft, sceneCount: 0);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.SetStatusAsync(script.Id, ScriptStatus.Approved));

        Assert.Equal(nameof(Script.Status), ex.Field);
        Assert.Equal(ScriptStatus.Draft, script.Status);
    }

    [Fact]
    public async Task SetStatus_SameStatus_DoesNothingAndDoesNotSave()
    {
        var script = await CreateScriptAsync(ScriptStatus.Approved);
        var updatedAt = script.UpdatedAtUtc;
        var updatesBefore = _scripts.UpdateCalls;
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetStatusAsync(script.Id, ScriptStatus.Approved);

        Assert.Equal(ScriptStatus.Approved, result.Status);
        Assert.Equal(updatedAt, result.UpdatedAtUtc);
        Assert.Equal(updatesBefore, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task SetStatus_UndefinedStatus_Throws()
    {
        var script = await CreateScriptAsync(ScriptStatus.Draft);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.SetStatusAsync(script.Id, (ScriptStatus)99));

        Assert.Equal(nameof(Script.Status), ex.Field);
    }

    [Fact]
    public async Task SetStatus_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.SetStatusAsync(999, ScriptStatus.Approved));
    }

    [Fact]
    public async Task Create_WithSourceJobId_SavesIt()
    {
        var script = await _service.CreateAsync(_idea.Id, "Titolo", null, null, sourceJobId: 7);

        Assert.Equal(7, script.SourceJobId);
        Assert.Equal(script.Id, (await _scripts.FindBySourceJobAsync(7))!.Id);
    }

    [Fact]
    public async Task Create_WithoutSourceJobId_LeavesItNull()
    {
        var script = await _service.CreateAsync(_idea.Id, "Titolo", null);

        Assert.Null(script.SourceJobId);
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

    private async Task<Script> CreateScriptAsync(ScriptStatus status, int sceneCount = 1)
    {
        var script = await _service.CreateAsync(
            _idea.Id, "Titolo", null, sceneCount > 0 ? Scenes(sceneCount) : null);

        if (status != ScriptStatus.Draft)
        {
            await _service.SetStatusAsync(script.Id, status);
        }

        return script;
    }

    private static List<SceneInput> Scenes(int count)
        => Enumerable.Range(1, count)
            .Select(i => new SceneInput($"Narrazione {i}", $"Visuale {i}", 5))
            .ToList();
}