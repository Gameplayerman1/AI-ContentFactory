using ContentFactory.Core.Images;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeImageGenerator : IImageGenerator
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] Trailer = { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

    public List<(string Prompt, string NegativePrompt, long Seed, string Path)> Calls { get; } = new();

    /// <summary>Se valorizzato, la chiamata con questo numero (da 1) fallisce.</summary>
    public int? FailOnCall { get; set; }

    public Task GenerateAsync(
        string prompt, string negativePrompt, long seed, string outputPath,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((prompt, negativePrompt, seed, outputPath));

        if (FailOnCall == Calls.Count)
        {
            throw new ImageGenerationException("ComfyUI non raggiungibile");
        }

        // Un PNG "completo" (firma e chunk finale), come quello prodotto dal generatore reale.
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllBytes(outputPath, Signature.Concat(Enumerable.Repeat((byte)Calls.Count, 16)).Concat(Trailer).ToArray());
        return Task.CompletedTask;
    }
}
