using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Tests.Web;

public sealed class ScriptImagesControllerTests : IDisposable
{
    private readonly SceneImageTestSupport _images = new();
    private readonly FakeScriptStore _scriptStore = new();
    private readonly ScriptImagesController _controller;
    private readonly Script _script;

    public ScriptImagesControllerTests()
    {
        var time = new TestTimeProvider(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
        _controller = new ScriptImagesController(
            new ScriptService(_scriptStore, new FakeIdeaStore(), time), _images.Options)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        _script = SceneImageTestSupport.NewScript(sceneCount: 3);
        _scriptStore.AddAsync(_script).GetAwaiter().GetResult();
    }

    public void Dispose() => _images.Dispose();

    // ---- Immagine disponibile ----

    [Fact]
    public async Task Scene_CompleteImage_ReturnsThePngWithSafeHeaders()
    {
        var png = SceneImageTestSupport.ValidPng(fill: 42);
        var path = _images.WriteImage(_script.Id, 2, png);

        var result = await _controller.Scene(_script.Id, 2, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("image/png", file.ContentType);
        Assert.Equal(png, file.FileContents);
        Assert.Equal(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero), file.LastModified);
        Assert.NotNull(file.EntityTag);
        Assert.Equal("nosniff", _controller.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.Equal("private, no-cache", _controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Scene_ServesOnlyTheRequestedScene()
    {
        _images.WriteImage(_script.Id, 1, SceneImageTestSupport.ValidPng(fill: 1));
        _images.WriteImage(_script.Id, 2, SceneImageTestSupport.ValidPng(fill: 2));

        var result = await _controller.Scene(_script.Id, 2, CancellationToken.None);

        Assert.Equal(SceneImageTestSupport.ValidPng(fill: 2), Assert.IsType<FileContentResult>(result).FileContents);
    }

    // ---- Script senza immagini o immagini non valide ----

    [Fact]
    public async Task Scene_ScriptWithoutImages_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Scene_ImagesFolderDoesNotExist_ReturnsNotFound()
    {
        Assert.False(Directory.Exists(_images.Directory));

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Scene_TruncatedPng_ReturnsNotFound()
    {
        var png = SceneImageTestSupport.ValidPng();
        _images.WriteImage(_script.Id, 1, png[..^4]);

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Scene_FileThatIsNotAPng_ReturnsNotFound()
    {
        _images.WriteImage(_script.Id, 1, System.Text.Encoding.UTF8.GetBytes("<html>non sono un'immagine</html>"));

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    // ---- Sicurezza ----

    [Fact]
    public async Task Scene_UnknownScript_ReturnsNotFound_EvenIfAFileExistsForThatId()
    {
        _images.WriteImage(99, 1);

        Assert.IsType<NotFoundResult>(await _controller.Scene(99, 1, CancellationToken.None));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public async Task Scene_OrderNotInTheScript_ReturnsNotFound_EvenIfAFileExists(int order)
    {
        // Il file esiste, ma la scena non appartiene allo script: non va servito.
        if (order > 0)
        {
            _images.WriteImage(_script.Id, order);
        }

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, order, CancellationToken.None));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Scene_NonPositiveScriptId_ReturnsNotFound(int scriptId)
    {
        Assert.IsType<NotFoundResult>(await _controller.Scene(scriptId, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Scene_DoesNotServeTheImageOfAnotherScript()
    {
        var other = SceneImageTestSupport.NewScript(sceneCount: 2);
        await _scriptStore.AddAsync(other);
        _images.WriteImage(other.Id, 1);

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Scene_ImagesFolderNotConfigured_ReturnsNotFound()
    {
        _images.WriteImage(_script.Id, 1);
        _images.Options.ImagesDirectory = string.Empty;

        Assert.IsType<NotFoundResult>(await _controller.Scene(_script.Id, 1, CancellationToken.None));
    }

    [Fact]
    public void Scene_IsAReadOnlyGetAction()
    {
        var method = typeof(ScriptImagesController).GetMethod(nameof(ScriptImagesController.Scene))!;

        Assert.NotEmpty(method.GetCustomAttributes(typeof(HttpGetAttribute), false));
        Assert.Empty(method.GetCustomAttributes(typeof(HttpPostAttribute), false));
    }
}
