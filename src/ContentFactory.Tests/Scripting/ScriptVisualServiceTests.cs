using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

public class ScriptVisualServiceTests
{
    private readonly FakeScriptStore _scripts = new();
    private readonly FakeVisualProfileStore _profiles = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ScriptVisualService _service;

    public ScriptVisualServiceTests()
    {
        _service = new ScriptVisualService(_scripts, _profiles, _time);
    }

    // ---- Assegnazione ----

    [Fact]
    public async Task Set_ActiveProfile_CopiesSnapshotAndSavesOnce()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetVisualProfileAsync(script.Id, profile.Id);

        Assert.Equal(profile.Id, result.VisualProfileId);
        Assert.NotNull(result.Visual);
        Assert.Equal(new VisualSnapshot("Storybook", "illustration", "watercolor", "pastel", "soft light", "blurry"), result.Visual);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
        Assert.Equal(1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Set_RejectedScript_IsAllowed()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Rejected);

        var result = await _service.SetVisualProfileAsync(script.Id, profile.Id);

        Assert.Equal(profile.Id, result.VisualProfileId);
    }

    [Fact]
    public async Task Snapshot_IsIndependentFromLaterProfileChanges()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, profile.Id);

        profile.Update("Rinominato", "film still", "", "teal", "dramatic", "cartoon", _time.Now);
        profile.SetActive(false, _time.Now);

        Assert.Equal("Storybook", script.Visual!.ProfileName);
        Assert.Equal("illustration", script.Visual.Style);
        Assert.Equal("blurry", script.Visual.NegativePrompt);
        Assert.Equal(profile.Id, script.VisualProfileId);
    }

    // ---- Cambio profilo ----

    [Fact]
    public async Task Set_AnotherProfile_ReplacesSnapshot()
    {
        var first = await AddProfileAsync("Storybook");
        var second = await AddProfileAsync("Cinematic", style: "film still");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, first.Id);

        var result = await _service.SetVisualProfileAsync(script.Id, second.Id);

        Assert.Equal(second.Id, result.VisualProfileId);
        Assert.Equal("Cinematic", result.Visual!.ProfileName);
        Assert.Equal("film still", result.Visual.Style);
        Assert.Equal(2, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Set_SameProfileAgain_RefreshesSnapshotFromCurrentProfile()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, profile.Id);
        profile.Update("Storybook", "new style", "", "", "", "", _time.Now);

        var result = await _service.SetVisualProfileAsync(script.Id, profile.Id);

        Assert.Equal("new style", result.Visual!.Style);
    }

    // ---- Rimozione ----

    [Fact]
    public async Task Clear_RemovesProfileAndSnapshot()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, profile.Id);
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetVisualProfileAsync(script.Id, null);

        Assert.Null(result.VisualProfileId);
        Assert.Null(result.Visual);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
        Assert.Equal(2, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Clear_WorksEvenIfOriginalProfileIsNowInactive()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, profile.Id);
        profile.SetActive(false, _time.Now);

        var result = await _service.SetVisualProfileAsync(script.Id, null);

        Assert.Null(result.Visual);
    }

    [Fact]
    public async Task Clear_WhenNoProfile_DoesNothingAndDoesNotSave()
    {
        var script = await AddScriptAsync(ScriptStatus.Draft);
        var updatedAt = script.UpdatedAtUtc;
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetVisualProfileAsync(script.Id, null);

        Assert.Null(result.Visual);
        Assert.Equal(updatedAt, result.UpdatedAtUtc);
        Assert.Equal(0, _scripts.UpdateCalls);
    }

    // ---- Errori ----

    [Fact]
    public async Task Set_UnknownProfile_ThrowsKeyNotFoundAndDoesNotChangeScript()
    {
        var script = await AddScriptAsync(ScriptStatus.Draft);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.SetVisualProfileAsync(script.Id, 999));

        Assert.Null(script.Visual);
        Assert.Equal(0, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Set_UnknownScript_ThrowsKeyNotFound()
    {
        var profile = await AddProfileAsync("Storybook");

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.SetVisualProfileAsync(999, profile.Id));
    }

    [Fact]
    public async Task Set_InactiveProfile_ThrowsAndKeepsPreviousSnapshot()
    {
        var active = await AddProfileAsync("Storybook");
        var inactive = await AddProfileAsync("Spento");
        inactive.SetActive(false, _time.Now);
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, active.Id);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.SetVisualProfileAsync(script.Id, inactive.Id));

        Assert.Equal(nameof(Script.VisualProfileId), ex.Field);
        Assert.Equal(active.Id, script.VisualProfileId);
        Assert.Equal("Storybook", script.Visual!.ProfileName);
        Assert.Equal(1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Set_ApprovedScript_ThrowsAndKeepsSnapshot()
    {
        var profile = await AddProfileAsync("Storybook");
        var script = await AddScriptAsync(ScriptStatus.Draft);
        await _service.SetVisualProfileAsync(script.Id, profile.Id);
        script.SetStatus(ScriptStatus.Approved, _time.Now);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.SetVisualProfileAsync(script.Id, null));

        Assert.Equal(nameof(Script.Status), ex.Field);
        Assert.NotNull(script.Visual);

        var other = await AddProfileAsync("Altro");
        await Assert.ThrowsAsync<ScriptValidationException>(
            () => _service.SetVisualProfileAsync(script.Id, other.Id));
        Assert.Equal(profile.Id, script.VisualProfileId);
        Assert.Equal(1, _scripts.UpdateCalls);
    }

    [Fact]
    public async Task Script_WithoutProfile_HasNullVisualByDefault()
    {
        var script = await AddScriptAsync(ScriptStatus.Draft);

        Assert.Null(script.VisualProfileId);
        Assert.Null(script.Visual);
    }

    // ---- Helper ----

    private async Task<VisualProfile> AddProfileAsync(string name, string style = "illustration")
    {
        var profile = new VisualProfile(name, style, "watercolor", "pastel", "soft light", "blurry", _time.Now);
        await _profiles.AddAsync(profile);
        return profile;
    }

    private async Task<Script> AddScriptAsync(ScriptStatus status)
    {
        var script = new Script(1, "Titolo", string.Empty, _time.Now);
        if (status != ScriptStatus.Draft)
        {
            script.SetStatus(status, _time.Now);
        }

        await _scripts.AddAsync(script);
        return script;
    }
}