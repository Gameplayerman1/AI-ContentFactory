using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ContentFactory.Tests.Web;

public sealed class ScriptsControllerVisualProfileTests : IDisposable
{
    private readonly SceneImageTestSupport _images = new();
    private readonly FakeScriptStore _scriptStore = new();
    private readonly FakeIdeaStore _ideaStore = new();
    private readonly FakeVisualProfileStore _profileStore = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly VisualProfileService _profiles;
    private readonly ScriptsController _controller;
    private readonly Script _script;

    public ScriptsControllerVisualProfileTests()
    {
        _profiles = new VisualProfileService(_profileStore, _time);
        _controller = new ScriptsController(
            new ScriptService(_scriptStore, _ideaStore, _time),
            new IdeaService(_ideaStore, new FakeChannelStore(), _time),
            new ScriptVisualService(_scriptStore, _profileStore, _time),
            _profiles,
            _images.Options)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider())
        };

        _ideaStore.AddAsync(new Idea(1, "Idea", string.Empty, _time.Now)).GetAwaiter().GetResult();
        _script = SceneImageTestSupport.NewScript(sceneCount: 3);
        _scriptStore.AddAsync(_script).GetAwaiter().GetResult();
    }

    public void Dispose() => _images.Dispose();

    private Task<VisualProfile> AddProfileAsync(string name = "Acquerello", string style = "watercolor")
        => _profiles.CreateAsync(name, style, "carta ruvida", "pastello", "luce morbida", "scuro, testo");

    private async Task<ScriptVisualInfo> InfoAsync(int? scriptId = null)
    {
        var view = Assert.IsType<ViewResult>(await _controller.Details(scriptId ?? _script.Id, CancellationToken.None));
        return Assert.IsType<ScriptDetailsViewModel>(view.Model).Visual;
    }

    private async Task<VisualProfile> AssignAsync(string name = "Acquerello")
    {
        var profile = await AddProfileAsync(name);
        await _controller.SetVisualProfile(_script.Id, profile.Id, CancellationToken.None);
        return profile;
    }

    private void Approve() => _script.SetStatus(ScriptStatus.Approved, _time.Now);

    private static void AssertRedirectsToDetails(IActionResult result, int id)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ScriptsController.Details), redirect.ActionName);
        Assert.Equal(id, redirect.RouteValues!["id"]);
    }

    // ---- Dettagli: profili disponibili e stato ----

    [Fact]
    public async Task Details_ScriptWithoutProfile_OffersOnlyActiveProfilesByNameAndShowsReminder()
    {
        await AddProfileAsync("Zeta");
        await AddProfileAsync("Alfa");
        var inactive = await AddProfileAsync("Spento");
        await _profiles.SetActiveAsync(inactive.Id, false);

        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.NoProfile, info.State);
        Assert.Equal(new[] { "Alfa", "Zeta" }, info.AvailableProfiles.Select(p => p.Name).ToArray());
        Assert.True(info.CanEdit);
        Assert.False(info.CanReapply);
        Assert.True(info.ShowApprovalReminder);
        Assert.Null(info.PreselectedProfileId);
    }

    [Fact]
    public async Task Details_ScriptWithoutProfile_StillWorksWhenNoProfileExists()
    {
        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.NoProfile, info.State);
        Assert.Empty(info.AvailableProfiles);
        Assert.True(info.ShowApprovalReminder); // il promemoria è solo un avviso
    }

    [Fact]
    public async Task Details_ReminderIsHiddenWhenThereAreNoScenesOrAProfileIsSelected()
    {
        var withoutScenes = SceneImageTestSupport.NewScript(sceneCount: 0);
        await _scriptStore.AddAsync(withoutScenes);
        Assert.False((await InfoAsync(withoutScenes.Id)).ShowApprovalReminder);

        await AssignAsync();
        Assert.False((await InfoAsync()).ShowApprovalReminder);
    }

    [Fact]
    public async Task Details_ApprovedScriptWithoutProfile_IsReadOnlyWithoutReminder()
    {
        Approve();

        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.NoProfile, info.State);
        Assert.False(info.CanEdit);
        Assert.False(info.CanReapply);
        Assert.False(info.ShowApprovalReminder);
    }

    [Fact]
    public async Task Details_AssignedProfileUnchanged_IsUpToDateAndPreselected()
    {
        var profile = await AssignAsync();

        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.UpToDate, info.State);
        Assert.True(info.CanReapply);
        Assert.Equal(profile.Id, info.PreselectedProfileId);
    }

    [Fact]
    public async Task Details_ProfileModifiedLater_ReportsChangeAndKeepsTheSavedSnapshot()
    {
        var profile = await AssignAsync();
        var saved = _script.Visual;

        await _profiles.UpdateAsync(profile.Id, "Acquerello", "stile completamente nuovo", null, null, null, null);
        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.ProfileChanged, info.State);
        Assert.True(info.CanReapply);
        Assert.Equal(saved, _script.Visual);
        Assert.Equal("watercolor", _script.Visual!.Style);
    }

    [Fact]
    public async Task Details_ProfileDeactivatedLater_KeepsSnapshotAndCannotReapply()
    {
        var profile = await AssignAsync();
        var other = await AddProfileAsync("Altro");
        var saved = _script.Visual;
        await _profiles.SetActiveAsync(profile.Id, false);

        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.ProfileDeactivated, info.State);
        Assert.False(info.CanReapply);
        Assert.Null(info.PreselectedProfileId);
        Assert.Equal(new[] { other.Id }, info.AvailableProfiles.Select(p => p.Id).ToArray());
        Assert.True(info.CanEdit);
        Assert.Equal(saved, _script.Visual);
        Assert.Equal(profile.Id, _script.VisualProfileId);
    }

    [Fact]
    public async Task Details_OriginProfileMissing_ReportsItAndKeepsSnapshot()
    {
        _script.SetVisual(999, new VisualSnapshot("Fantasma", "s", "t", "p", "l", "n"), _time.Now);

        var info = await InfoAsync();

        Assert.Equal(ScriptVisualState.ProfileNotFound, info.State);
        Assert.False(info.CanReapply);
        Assert.Equal("Fantasma", _script.Visual!.ProfileName);
    }

    [Fact]
    public async Task Details_ApprovedScriptWithProfile_CannotBeEdited()
    {
        await AssignAsync();
        Approve();

        var info = await InfoAsync();

        Assert.False(info.CanEdit);
        Assert.False(info.CanReapply);
        Assert.False(info.ShowApprovalReminder);
    }

    // ---- Assegnazione e riapplicazione ----

    [Fact]
    public async Task SetVisualProfile_AssignsTheProfileAndSavesItsSnapshot()
    {
        var profile = await AddProfileAsync();

        var result = await _controller.SetVisualProfile(_script.Id, profile.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Equal(profile.Id, _script.VisualProfileId);
        Assert.Equal(VisualSnapshot.From(profile), _script.Visual);
        Assert.Equal("Profilo visivo \"Acquerello\" assegnato.", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task SetVisualProfile_SameProfileAgain_RefreshesTheSnapshotFromTheCurrentProfile()
    {
        var profile = await AssignAsync();
        await _profiles.UpdateAsync(profile.Id, "Acquerello", "stile nuovo", null, null, null, null);
        Assert.Equal("watercolor", _script.Visual!.Style);

        var result = await _controller.SetVisualProfile(_script.Id, profile.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Equal("stile nuovo", _script.Visual!.Style);
        Assert.Contains("riapplicato", (string)_controller.TempData["Message"]!);
        Assert.Equal(ScriptVisualState.UpToDate, (await InfoAsync()).State);
    }

    [Fact]
    public async Task SetVisualProfile_AnotherProfile_ReplacesProfileAndSnapshot()
    {
        await AssignAsync("Primo");
        var second = await AddProfileAsync("Secondo", "pixel art");

        await _controller.SetVisualProfile(_script.Id, second.Id, CancellationToken.None);

        Assert.Equal(second.Id, _script.VisualProfileId);
        Assert.Equal("pixel art", _script.Visual!.Style);
        Assert.Contains("assegnato", (string)_controller.TempData["Message"]!);
    }

    [Fact]
    public async Task SetVisualProfile_NoSelection_ShowsErrorAndChangesNothing()
    {
        await AddProfileAsync();

        var result = await _controller.SetVisualProfile(_script.Id, null, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Equal("Seleziona un profilo visivo.", _controller.TempData["Error"]);
        Assert.Null(_script.Visual);
        Assert.Null(_script.VisualProfileId);
    }

    [Fact]
    public async Task SetVisualProfile_InactiveProfile_IsRejectedAndKeepsThePreviousSnapshot()
    {
        var current = await AssignAsync("Corrente");
        var inactive = await AddProfileAsync("Spento");
        await _profiles.SetActiveAsync(inactive.Id, false);
        var saved = _script.Visual;

        var result = await _controller.SetVisualProfile(_script.Id, inactive.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Contains("disattivato", (string)_controller.TempData["Error"]!);
        Assert.Equal(current.Id, _script.VisualProfileId);
        Assert.Equal(saved, _script.Visual);
    }

    [Fact]
    public async Task SetVisualProfile_ApprovedScript_IsRejectedAndChangesNothing()
    {
        var profile = await AddProfileAsync();
        Approve();

        var result = await _controller.SetVisualProfile(_script.Id, profile.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Contains("approvato", (string)_controller.TempData["Error"]!);
        Assert.Null(_script.Visual);
    }

    [Fact]
    public async Task SetVisualProfile_UnknownScript_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.SetVisualProfile(999, 1, CancellationToken.None));
    }

    [Fact]
    public async Task SetVisualProfile_UnknownProfile_ThrowsKeyNotFoundAndChangesNothing()
    {
        // Il filtro [NotFoundOnKeyNotFound] la trasforma in 404 durante una richiesta reale.
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _controller.SetVisualProfile(_script.Id, 999, CancellationToken.None));

        Assert.Null(_script.Visual);
    }

    [Fact]
    public async Task SetVisualProfile_DoesNotTouchAlreadyGeneratedImages()
    {
        var path = _images.WriteImage(_script.Id, 1, SceneImageTestSupport.ValidPng(fill: 9));
        var before = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        var profile = await AddProfileAsync();

        await _controller.SetVisualProfile(_script.Id, profile.Id, CancellationToken.None);
        await _controller.ClearVisualProfile(_script.Id, CancellationToken.None);

        Assert.Equal(before.Item1, File.ReadAllBytes(path));
        Assert.Equal(before.Item2, File.GetLastWriteTimeUtc(path));
    }

    // ---- Rimozione ----

    [Fact]
    public async Task ClearVisualProfile_RemovesProfileAndSnapshot()
    {
        await AssignAsync();

        var result = await _controller.ClearVisualProfile(_script.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Null(_script.Visual);
        Assert.Null(_script.VisualProfileId);
        Assert.Equal("Profilo visivo rimosso.", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task ClearVisualProfile_ScriptWithoutProfile_ChangesNothing()
    {
        var result = await _controller.ClearVisualProfile(_script.Id, CancellationToken.None);

        AssertRedirectsToDetails(result, _script.Id);
        Assert.Equal("Lo script non ha un profilo visivo.", _controller.TempData["Message"]);
        Assert.Null(_script.Visual);
    }

    [Fact]
    public async Task ClearVisualProfile_ApprovedScript_IsRejectedAndKeepsTheSnapshot()
    {
        await AssignAsync();
        var saved = _script.Visual;
        Approve();

        await _controller.ClearVisualProfile(_script.Id, CancellationToken.None);

        Assert.Contains("approvato", (string)_controller.TempData["Error"]!);
        Assert.Equal(saved, _script.Visual);
    }

    [Fact]
    public async Task ClearVisualProfile_UnknownScript_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.ClearVisualProfile(999, CancellationToken.None));
    }

    // ---- Convenzioni ----

    [Theory]
    [InlineData(nameof(ScriptsController.SetVisualProfile))]
    [InlineData(nameof(ScriptsController.ClearVisualProfile))]
    public void NewActions_ArePostOnlyAndProtectedByAntiForgeryToken(string action)
    {
        var method = typeof(ScriptsController).GetMethod(action)!;

        Assert.NotEmpty(method.GetCustomAttributes(typeof(HttpPostAttribute), false));
        Assert.NotEmpty(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }
}
