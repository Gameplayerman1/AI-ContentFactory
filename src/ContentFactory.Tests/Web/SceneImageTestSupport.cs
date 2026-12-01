using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Images;

namespace ContentFactory.Tests.Web;

/// <summary>Cartella temporanea delle immagini e PNG di prova per i test dell'anteprima.</summary>
public sealed class SceneImageTestSupport : IDisposable
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] Trailer = { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

    public SceneImageTestSupport()
    {
        Directory = Path.Combine(Path.GetTempPath(), "cf-preview-tests-" + Guid.NewGuid().ToString("N"));
        Options = new ComfyUiOptions { ImagesDirectory = Directory };
    }

    public string Directory { get; }

    public ComfyUiOptions Options { get; }

    /// <summary>Un PNG "completo" per il controllo di firma e chunk finale (non serve che sia decodificabile).</summary>
    public static byte[] ValidPng(byte fill = 7)
        => Signature.Concat(Enumerable.Repeat(fill, 32)).Concat(Trailer).ToArray();

    public string WriteImage(int scriptId, int order, byte[]? content = null)
    {
        var path = Options.OutputPathFor(scriptId, order);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content ?? ValidPng());
        return path;
    }

    /// <summary>Script di prova con le scene 1..<paramref name="sceneCount"/>.</summary>
    public static Script NewScript(int sceneCount = 3)
    {
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var script = new Script(1, "Titolo", "Hook", now);
        script.ReplaceScenes(
            Enumerable.Range(1, sceneCount).Select(i => new SceneInput($"N{i}", $"V{i}", 5)).ToList(), now);
        typeof(Script).GetProperty(nameof(Script.Id))!.SetValue(script, 1);
        return script;
    }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(Directory))
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
