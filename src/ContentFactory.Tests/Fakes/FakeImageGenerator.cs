using ContentFactory.Core.Images;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeImageGenerator : IImageGenerator
{
    public List<(string Prompt, long Seed, string Path)> Calls { get; } = new();

    /// <summary>Se valorizzato, la chiamata con questo numero (da 1) fallisce.</summary>
    public int? FailOnCall { get; set; }

    public Task GenerateAsync(string prompt, long seed, string outputPath, CancellationToken cancellationToken = default)
    {
        Calls.Add((prompt, seed, outputPath));

        if (FailOnCall == Calls.Count)
        {
            throw new ImageGenerationException("ComfyUI non raggiungibile");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath, "png");
        return Task.CompletedTask;
    }
}