using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;
using ContentFactory.Infrastructure.Video;
using ContentFactory.Infrastructure.Images;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Video;

public class FfmpegVideoRendererTests
{
    [Fact]
    public void WrapText_SplitsOnWordsWithinMaxLength()
    {
        var wrapped = FfmpegVideoRenderer.WrapText("uno due tre quattro cinque sei sette", 10);

        var lines = wrapped.Split('\n');
        Assert.True(lines.Length > 1);
        Assert.All(lines, l => Assert.True(l.Length <= 10));
        Assert.Equal("uno due tre quattro cinque sei sette", string.Join(' ', lines));
    }

    [Fact]
    public void WrapText_BreaksVeryLongWordsAndTruncatesLongText()
    {
        var longWord = FfmpegVideoRenderer.WrapText(new string('a', 30), 10);
        Assert.All(longWord.Split('\n'), l => Assert.True(l.Length <= 10));

        var truncated = FfmpegVideoRenderer.WrapText(string.Join(' ', Enumerable.Repeat("parola", 200)));
        Assert.EndsWith("…", truncated);
        Assert.True(truncated.Replace("\n", " ").Length <= 301);
    }

    [Fact]
    public void EscapeFilterPath_UsesForwardSlashesAndEscapesColon()
    {
        Assert.Equal("C\\:/Windows/Fonts/arial.ttf", FfmpegVideoRenderer.EscapeFilterPath(@"C:\Windows\Fonts\arial.ttf"));
    }

    [Fact]
    public void BuildClipArguments_ContainsVerticalSizeDurationAndInputs()
    {
        var args = FfmpegVideoRenderer.BuildClipArguments(
            "scene-1.wav", "scene-1.txt", "clip-1.mp4", 4.5, "C:/Windows/Fonts/arial.ttf", "0x1e293b");

        Assert.Contains(args, a => a.Contains("s=1080x1920"));
        Assert.Contains(args, a => a.Contains("textfile=scene-1.txt"));
        Assert.Equal("4.5", args[args.IndexOf("-t") + 1]);
        Assert.Contains("scene-1.wav", args);
        Assert.Equal("clip-1.mp4", args[^1]);
        Assert.Contains("libx264", args);
        Assert.Contains("aac", args);
    }

    [Fact]
    public async Task Render_MissingTools_ThrowsVideoRenderExceptionAndCreatesNothing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "cf-render-tests-" + Guid.NewGuid().ToString("N"));
        var renderer = new FfmpegVideoRenderer(
        new VideoOptions
        {
            PiperPath = @"Z:\non-esiste\piper.exe",
            VoiceModelPath = @"Z:\non-esiste\voce.onnx",
            VoiceConfigPath = @"Z:\non-esiste\voce.onnx.json",
            FfmpegPath = @"Z:\non-esiste\ffmpeg.exe",
            FfprobePath = @"Z:\non-esiste\ffprobe.exe",
            OutputDirectory = directory
        },
        new ComfyUiOptions(),
        NullLogger<FfmpegVideoRenderer>.Instance);

        var script = new Script(1, "Titolo", string.Empty, DateTime.UtcNow);
        script.ReplaceScenes(new[] { new SceneInput("N", "V", 5) }, DateTime.UtcNow);

        await Assert.ThrowsAsync<VideoRenderException>(
            () => renderer.RenderAsync(script, Path.Combine(directory, "video-1.mp4")));

        Assert.False(Directory.Exists(directory));
    }


    [Fact]
    public void BuildSceneClipArguments_WithImage_UsesLoopedImageScaledAndCroppedWithoutText()
    {
        var args = FfmpegVideoRenderer.BuildSceneClipArguments(
            @"F:\img\script-1\scene-1.png", "scene-1.wav", "scene-1.txt", "clip-1.mp4", 4.5,
            "C:/Windows/Fonts/arial.ttf", "0x1e293b");

        Assert.Equal("1", args[args.IndexOf("-loop") + 1]);
        Assert.Equal(@"F:\img\script-1\scene-1.png", args[args.IndexOf("-loop") + 5]);
        Assert.Contains("scene-1.wav", args);
        Assert.Contains(args, a => a.Contains("scale=1080:1920") && a.Contains("crop=1080:1920"));
        Assert.DoesNotContain(args, a => a.Contains("drawtext"));
        Assert.DoesNotContain("lavfi", args);
        Assert.Equal("4.5", args[args.IndexOf("-t") + 1]);
        Assert.Equal("clip-1.mp4", args[^1]);
        Assert.Contains("libx264", args);
        Assert.Contains("aac", args);
    }

    [Fact]
    public void BuildSceneClipArguments_WithoutImage_KeepsSolidBackgroundWithText()
    {
        var withoutImage = FfmpegVideoRenderer.BuildSceneClipArguments(
            null, "scene-1.wav", "scene-1.txt", "clip-1.mp4", 4.5, "C:/Windows/Fonts/arial.ttf", "0x1e293b");
        var previous = FfmpegVideoRenderer.BuildClipArguments(
            "scene-1.wav", "scene-1.txt", "clip-1.mp4", 4.5, "C:/Windows/Fonts/arial.ttf", "0x1e293b");

        Assert.Equal(previous, withoutImage);
        Assert.Contains(withoutImage, a => a.Contains("drawtext"));
        Assert.DoesNotContain("-loop", withoutImage);
    }
}