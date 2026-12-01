using ContentFactory.Core.Formats;
using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Formats;

public class GenerationFormatServiceTests
{
    private readonly FakeGenerationFormatStore _store = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly GenerationFormatService _service;

    public GenerationFormatServiceTests()
    {
        _service = new GenerationFormatService(_store, _time);
    }

    private Task<GenerationFormat> CreateValid(string name = "Short")
        => _service.CreateAsync(name, 5, 8, 3, 10, 60, 3, "chiusura con invito");

    // ---- Default di sistema ----

    [Fact]
    public void Default_HasExpectedValuesAndRespectsAbsoluteLimits()
    {
        var d = GenerationFormat.Default;

        Assert.Equal(0, d.Id);
        Assert.Equal((5, 8, 3, 10, 60, 3), (d.MinScenes, d.MaxScenes, d.MinSceneSeconds, d.MaxSceneSeconds, d.MaxTotalSeconds, d.HookTargetSeconds));
        Assert.InRange(d.MinScenes, 1, Script.MaxScenes);
        Assert.InRange(d.MaxScenes, d.MinScenes, Script.MaxScenes);
        Assert.InRange(d.MinSceneSeconds, Scene.MinDurationSeconds, Scene.MaxDurationSeconds);
        Assert.InRange(d.MaxSceneSeconds, d.MinSceneSeconds, Scene.MaxDurationSeconds);
        Assert.True(d.MaxTotalSeconds >= d.MinScenes * d.MinSceneSeconds);
        Assert.True(d.IsActive);
    }

    [Fact]
    public void Default_ReturnsIndependentInstanceOnEveryAccess()
    {
        var first = GenerationFormat.Default;
        Assert.NotSame(first, GenerationFormat.Default);

        // Modifico l'istanza ottenuta: un accesso successivo non deve risentirne.
        first.Update("Alterato", 1, 2, 4, 6, 99, 0, "istruzioni", _time.Now);
        first.SetActive(false, _time.Now);

        var second = GenerationFormat.Default;

        Assert.Equal("Predefinito", second.Name);
        Assert.Equal((5, 8, 3, 10, 60, 3), (second.MinScenes, second.MaxScenes, second.MinSceneSeconds, second.MaxSceneSeconds, second.MaxTotalSeconds, second.HookTargetSeconds));
        Assert.Equal(string.Empty, second.Instructions);
        Assert.True(second.IsActive);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), second.UpdatedAtUtc);
    }

    // ---- Create ----

    [Fact]
    public async Task Create_ValidData_SetsFieldsActiveAndUtcDates()
    {
        var f = await _service.CreateAsync("  Short  ", 5, 8, 3, 10, 60, 3, "  istruzioni  ");

        Assert.True(f.Id > 0);
        Assert.Equal("Short", f.Name);
        Assert.Equal(5, f.MinScenes);
        Assert.Equal(8, f.MaxScenes);
        Assert.Equal(3, f.MinSceneSeconds);
        Assert.Equal(10, f.MaxSceneSeconds);
        Assert.Equal(60, f.MaxTotalSeconds);
        Assert.Equal(3, f.HookTargetSeconds);
        Assert.Equal("istruzioni", f.Instructions);
        Assert.True(f.IsActive);
        Assert.Equal(_time.Now, f.CreatedAtUtc);
        Assert.Equal(_time.Now, f.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, f.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task Create_NullInstructionsAndZeroHook_AreAccepted()
    {
        var f = await _service.CreateAsync("Lungo", 1, 1, 30, 30, 30, 0, null);

        Assert.Equal(string.Empty, f.Instructions);
        Assert.Equal(0, f.HookTargetSeconds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyName_Throws(string? name)
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync(name, 5, 8, 3, 10, 60, 3, null));

        Assert.Equal(nameof(GenerationFormat.Name), ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_NameAtMaxLengthSucceedsAndAboveThrows()
    {
        var ok = await _service.CreateAsync(new string('a', GenerationFormat.NameMaxLength), 5, 8, 3, 10, 60, 3, null);
        Assert.Equal(GenerationFormat.NameMaxLength, ok.Name.Length);

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync(new string('b', GenerationFormat.NameMaxLength + 1), 5, 8, 3, 10, 60, 3, null));
        Assert.Equal(nameof(GenerationFormat.Name), ex.Field);
    }

    [Fact]
    public async Task Create_InstructionsTooLong_Throws()
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync(
                "Nome", 5, 8, 3, 10, 60, 3, new string('x', GenerationFormat.InstructionsMaxLength + 1)));

        Assert.Equal(nameof(GenerationFormat.Instructions), ex.Field);
    }

    [Theory]
    [InlineData("Storybook")]
    [InlineData("storybook")]
    [InlineData("  STORYBOOK ")]
    public async Task Create_DuplicateName_ThrowsIgnoringCase(string duplicate)
    {
        await _service.CreateAsync("Storybook", 5, 8, 3, 10, 60, 3, null);

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync(duplicate, 5, 8, 3, 10, 60, 3, null));

        Assert.Equal(nameof(GenerationFormat.Name), ex.Field);
        Assert.Equal(1, _store.Count);
    }

    // ---- Limiti assoluti (riferiti alle costanti di Script e Scene) ----

    [Fact]
    public async Task Create_ScenesAtAbsoluteLimits_Succeeds()
    {
        var f = await _service.CreateAsync(
            "Limiti", 1, Script.MaxScenes, Scene.MinDurationSeconds, Scene.MaxDurationSeconds,
            Script.MaxScenes * Scene.MaxDurationSeconds, 0, null);

        Assert.Equal(Script.MaxScenes, f.MaxScenes);
        Assert.Equal(Scene.MaxDurationSeconds, f.MaxSceneSeconds);
    }

    [Theory]
    [InlineData(0, 5, nameof(GenerationFormat.MinScenes))]
    [InlineData(-1, 5, nameof(GenerationFormat.MinScenes))]
    [InlineData(Script.MaxScenes + 1, Script.MaxScenes + 1, nameof(GenerationFormat.MinScenes))]
    [InlineData(5, 4, nameof(GenerationFormat.MaxScenes))]
    [InlineData(5, Script.MaxScenes + 1, nameof(GenerationFormat.MaxScenes))]
    public async Task Create_InvalidSceneCounts_ThrowWithField(int min, int max, string field)
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync("Nome", min, max, 3, 10, 10_000, 3, null));

        Assert.Equal(field, ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Theory]
    [InlineData(0, 10, nameof(GenerationFormat.MinSceneSeconds))]
    [InlineData(Scene.MaxDurationSeconds + 1, Scene.MaxDurationSeconds + 1, nameof(GenerationFormat.MinSceneSeconds))]
    [InlineData(5, 4, nameof(GenerationFormat.MaxSceneSeconds))]
    [InlineData(5, Scene.MaxDurationSeconds + 1, nameof(GenerationFormat.MaxSceneSeconds))]
    public async Task Create_InvalidSceneDurations_ThrowWithField(int min, int max, string field)
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync("Nome", 5, 8, min, max, 10_000, 3, null));

        Assert.Equal(field, ex.Field);
        Assert.Equal(0, _store.Count);
    }

    // ---- Coerenza interna ----

    [Fact]
    public async Task Create_TotalBelowMinimumPossible_Throws()
    {
        // 5 scene da almeno 3 s richiedono almeno 15 s.
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync("Nome", 5, 8, 3, 10, 14, 3, null));

        Assert.Equal(nameof(GenerationFormat.MaxTotalSeconds), ex.Field);
    }

    [Fact]
    public async Task Create_TotalExactlyMinimumPossible_Succeeds()
    {
        var f = await _service.CreateAsync("Nome", 5, 8, 3, 10, 15, 3, null);

        Assert.Equal(15, f.MaxTotalSeconds);
    }

    [Fact]
    public async Task Create_NegativeHookTarget_Throws()
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync("Nome", 5, 8, 3, 10, 60, -1, null));

        Assert.Equal(nameof(GenerationFormat.HookTargetSeconds), ex.Field);
    }

    [Fact]
    public async Task Create_TotalAboveReachableMaximum_Throws()
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync(
                "Nome", 5, 8, 3, 10, Script.MaxScenes * Scene.MaxDurationSeconds + 1, 3, null));

        Assert.Equal(nameof(GenerationFormat.MaxTotalSeconds), ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_HookTargetAboveTotal_Throws()
    {
        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.CreateAsync("Nome", 5, 8, 3, 10, 60, 61, null));

        Assert.Equal(nameof(GenerationFormat.HookTargetSeconds), ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_HookTargetEqualToTotal_Succeeds()
    {
        var f = await _service.CreateAsync("Nome", 5, 8, 3, 10, 60, 60, null);

        Assert.Equal(60, f.HookTargetSeconds);
    }

    [Fact]
    public async Task Update_HookTargetAboveTotal_ThrowsAndDoesNotChange()
    {
        var f = await CreateValid();

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.UpdateAsync(f.Id, "Short", 5, 8, 3, 10, 60, 100, null));

        Assert.Equal(nameof(GenerationFormat.HookTargetSeconds), ex.Field);
        Assert.Equal(3, f.HookTargetSeconds);
    }

    // ---- Get / List ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        Assert.Null(await _service.GetAsync(999));
    }

    [Fact]
    public async Task List_ReturnsFormatsOrderedByName()
    {
        await CreateValid("Zeta");
        await CreateValid("alfa");
        await CreateValid("Beta");

        var list = await _service.ListAsync();

        Assert.Equal(new[] { "alfa", "Beta", "Zeta" }, list.Select(f => f.Name).ToArray());
    }

    // ---- Update ----

    [Fact]
    public async Task Update_ChangesFieldsAndUpdatedAt_KeepsActiveAndCreatedAt()
    {
        var f = await CreateValid("Vecchio");
        var created = f.CreatedAtUtc;
        _time.Advance(TimeSpan.FromMinutes(5));

        var updated = await _service.UpdateAsync(f.Id, "  Nuovo ", 3, 4, 5, 15, 50, 0, null);

        Assert.Equal("Nuovo", updated.Name);
        Assert.Equal((3, 4, 5, 15, 50, 0), (updated.MinScenes, updated.MaxScenes, updated.MinSceneSeconds, updated.MaxSceneSeconds, updated.MaxTotalSeconds, updated.HookTargetSeconds));
        Assert.Equal(string.Empty, updated.Instructions);
        Assert.True(updated.IsActive);
        Assert.Equal(created, updated.CreatedAtUtc);
        Assert.Equal(_time.Now, updated.UpdatedAtUtc);
        Assert.Equal(1, _store.UpdateCalls);
    }

    [Fact]
    public async Task Update_SameNameOfSameFormat_Succeeds()
    {
        var f = await CreateValid("Short");

        var updated = await _service.UpdateAsync(f.Id, "SHORT", 5, 8, 3, 10, 60, 3, null);

        Assert.Equal("SHORT", updated.Name);
    }

    [Fact]
    public async Task Update_NameOfAnotherFormat_ThrowsAndDoesNotSave()
    {
        await CreateValid("Primo");
        var second = await CreateValid("Secondo");

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.UpdateAsync(second.Id, "primo", 5, 8, 3, 10, 60, 3, null));

        Assert.Equal(nameof(GenerationFormat.Name), ex.Field);
        Assert.Equal(0, _store.UpdateCalls);
        Assert.Equal("Secondo", second.Name);
    }

    [Fact]
    public async Task Update_InvalidData_ThrowsAndDoesNotChangeOrSave()
    {
        var f = await CreateValid("Short");

        var ex = await Assert.ThrowsAsync<GenerationFormatValidationException>(
            () => _service.UpdateAsync(f.Id, "Short", 9, 8, 3, 10, 60, 3, null));

        Assert.Equal(nameof(GenerationFormat.MaxScenes), ex.Field);
        Assert.Equal(0, _store.UpdateCalls);
        Assert.Equal(5, f.MinScenes);
    }

    [Fact]
    public async Task Update_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(999, "Nome", 5, 8, 3, 10, 60, 3, null));
    }

    // ---- SetActive ----

    [Fact]
    public async Task SetActive_TogglesFlagAndUpdatesDate()
    {
        var f = await CreateValid();
        _time.Advance(TimeSpan.FromMinutes(5));

        var off = await _service.SetActiveAsync(f.Id, false);
        Assert.False(off.IsActive);
        Assert.Equal(_time.Now, off.UpdatedAtUtc);

        var on = await _service.SetActiveAsync(f.Id, true);
        Assert.True(on.IsActive);
        Assert.Equal(2, _store.UpdateCalls);
    }

    [Fact]
    public async Task SetActive_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.SetActiveAsync(999, false));
    }
}