using ContentFactory.Web.Helpers;

namespace ContentFactory.Tests.Web;

public sealed class SceneImageFilesTests : IDisposable
{
    private readonly SceneImageTestSupport _images = new();

    public void Dispose() => _images.Dispose();

    [Fact]
    public void TryGetPath_ValidIds_ReturnsTheExpectedPathInsideTheImagesFolder()
    {
        var path = SceneImageFiles.TryGetPath(_images.Options, 7, 3);

        Assert.Equal(Path.GetFullPath(Path.Combine(_images.Directory, "script-7", "scene-3.png")), path);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void TryGetPath_NonPositiveIds_ReturnsNull(int scriptId, int order)
    {
        Assert.Null(SceneImageFiles.TryGetPath(_images.Options, scriptId, order));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryGetPath_ImagesFolderNotConfigured_ReturnsNull(string directory)
    {
        _images.Options.ImagesDirectory = directory;

        Assert.Null(SceneImageFiles.TryGetPath(_images.Options, 1, 1));
    }

    [Fact]
    public void TryGetPath_InvalidFolderName_ReturnsNullInsteadOfThrowing()
    {
        _images.Options.ImagesDirectory = "C:\\cartella\0non-valida";

        Assert.Null(SceneImageFiles.TryGetPath(_images.Options, 1, 1));
    }

    [Fact]
    public void GetGenerated_ReturnsOnlyScenesWithACompletePng()
    {
        var script = SceneImageTestSupport.NewScript(sceneCount: 4);
        _images.WriteImage(script.Id, 1);
        _images.WriteImage(script.Id, 3);
        _images.WriteImage(script.Id, 4, SceneImageTestSupport.ValidPng()[..10]); // incompleto

        var generated = SceneImageFiles.GetGenerated(_images.Options, script);

        Assert.Equal(new[] { 1, 3 }, generated.Keys.OrderBy(k => k).ToArray());
        Assert.All(generated.Values, d => Assert.Equal(DateTimeKind.Utc, d.Kind));
    }

    [Fact]
    public void GetGenerated_IgnoresImagesOfOtherScriptsAndScenesNotInTheScript()
    {
        var script = SceneImageTestSupport.NewScript(sceneCount: 2);
        _images.WriteImage(99, 1);
        _images.WriteImage(script.Id, 5);

        Assert.Empty(SceneImageFiles.GetGenerated(_images.Options, script));
    }

    [Fact]
    public void GetGenerated_WithoutImagesFolder_ReturnsEmpty()
    {
        var script = SceneImageTestSupport.NewScript();

        Assert.Empty(SceneImageFiles.GetGenerated(_images.Options, script));
    }

    [Fact]
    public void GetGenerated_ImagesFolderNotConfigured_ReturnsEmpty()
    {
        _images.Options.ImagesDirectory = string.Empty;

        Assert.Empty(SceneImageFiles.GetGenerated(_images.Options, SceneImageTestSupport.NewScript()));
    }
}
