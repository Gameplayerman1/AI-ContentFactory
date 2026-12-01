using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Tests.Web;

public sealed class ScriptsControllerDetailsTests : IDisposable
{
    private readonly SceneImageTestSupport _images = new();
    private readonly FakeScriptStore _scriptStore = new();
    private readonly FakeIdeaStore _ideaStore = new();
    private readonly ScriptsController _controller;
    private readonly Script _script;

    public ScriptsControllerDetailsTests()
    {
        var time = new TestTimeProvider(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
        var profileStore = new FakeVisualProfileStore();
        _controller = new ScriptsController(
            new ScriptService(_scriptStore, _ideaStore, time),
            new IdeaService(_ideaStore, new FakeChannelStore(), time),
            new ScriptVisualService(_scriptStore, profileStore, time),
            new VisualProfileService(profileStore, time),
            _images.Options);

        _ideaStore.AddAsync(new Idea(1, "Idea", string.Empty, time.Now)).GetAwaiter().GetResult();
        _script = SceneImageTestSupport.NewScript(sceneCount: 3);
        _scriptStore.AddAsync(_script).GetAwaiter().GetResult();
    }

    public void Dispose() => _images.Dispose();

    private async Task<ScriptDetailsViewModel> DetailsAsync()
    {
        var view = Assert.IsType<ViewResult>(await _controller.Details(_script.Id, CancellationToken.None));
        return Assert.IsType<ScriptDetailsViewModel>(view.Model);
    }

    [Fact]
    public async Task Details_ScriptWithoutImages_HasNoImagesAndDoesNotFail()
    {
        var model = await DetailsAsync();

        Assert.Same(_script, model.Script);
        Assert.Empty(model.Images);
    }

    [Fact]
    public async Task Details_ListsOnlyScenesWithCompleteImages()
    {
        _images.WriteImage(_script.Id, 1);
        _images.WriteImage(_script.Id, 3);
        _images.WriteImage(_script.Id, 2, SceneImageTestSupport.ValidPng()[..12]); // incompleto

        var model = await DetailsAsync();

        Assert.Equal(new[] { 1, 3 }, model.Images.Keys.OrderBy(k => k).ToArray());
    }

    [Fact]
    public async Task Details_IgnoresImagesOfOtherScripts()
    {
        _images.WriteImage(99, 1);

        Assert.Empty((await DetailsAsync()).Images);
    }

    [Fact]
    public async Task Details_ImagesFolderNotConfigured_HasNoImages()
    {
        _images.WriteImage(_script.Id, 1);
        _images.Options.ImagesDirectory = string.Empty;

        Assert.Empty((await DetailsAsync()).Images);
    }

    [Fact]
    public async Task Details_UnknownScript_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Details(999, CancellationToken.None));
    }
}
