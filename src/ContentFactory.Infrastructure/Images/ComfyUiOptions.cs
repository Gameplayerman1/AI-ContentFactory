namespace ContentFactory.Infrastructure.Images;

public class ComfyUiOptions
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:8188";
    public string WorkflowPath { get; set; } = string.Empty;
    public string ImagesDirectory { get; set; } = string.Empty;

    public string NegativePrompt { get; set; } =
        "photorealistic, horror, scary, dark atmosphere, blurry, low quality, distorted face, extra limbs, extra fingers, text, watermark.";

    /// <summary>Suffisso di stile aggiunto al prompt di ogni scena (facoltativo).</summary>
    public string StylePromptSuffix { get; set; } = string.Empty;

    public int Width { get; set; } = 832;
    public int Height { get; set; } = 1472;

    /// <summary>Timeout per singola immagine, incluse attesa in coda e generazione.</summary>
    public int TimeoutSeconds { get; set; } = 300;

    public int PollIntervalMilliseconds { get; set; } = 1000;

    /// <summary>Percorso deterministico dell'immagine di una scena.</summary>
    public string OutputPathFor(int scriptId, int sceneOrder)
        => Path.Combine(ImagesDirectory, $"script-{scriptId}", $"scene-{sceneOrder}.png");
}