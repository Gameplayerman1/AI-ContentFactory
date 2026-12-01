namespace ContentFactory.Infrastructure.Images;

public class ComfyUiOptions
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:8188";
    public string WorkflowPath { get; set; } = string.Empty;
    public string ImagesDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Negative prompt usato quando il profilo visivo dello script non ne ha uno proprio.
    /// Volutamente neutro (solo qualità tecnica): lo stile appartiene ai profili visivi, non al generatore.
    /// </summary>
    public string NegativePrompt { get; set; } =
        "blurry, low quality, distorted, deformed, extra limbs, extra fingers, text, watermark, signature";

    /// <summary>Suffisso di stile aggiunto per ultimo al prompt di ogni scena (facoltativo).</summary>
    public string StylePromptSuffix { get; set; } = string.Empty;

    public int Width { get; set; } = 832;
    public int Height { get; set; } = 1472;

    /// <summary>Timeout per singola immagine, incluse attesa in coda e generazione.</summary>
    public int TimeoutSeconds { get; set; } = 300;

    public int PollIntervalMilliseconds { get; set; } = 1000;

    /// <summary>Percorso deterministico dell'immagine di una scena.</summary>
    public string OutputPathFor(int scriptId, int sceneOrder)
        => Path.Combine(ImagesDirectory, $"script-{scriptId}", $"scene-{sceneOrder}.png");

    /// <summary>
    /// Percorso stabile delle traduzioni inglesi delle descrizioni di uno script: nella cartella dello script,
    /// accanto alle sue immagini (non in una cartella legata a un job).
    /// </summary>
    public string TranslationPathFor(int scriptId)
        => Path.Combine(ImagesDirectory, $"script-{scriptId}", "visual-descriptions.en.json");

    /// <summary>Percorso deterministico dei metadati dell'immagine di una scena (accanto al PNG).</summary>
    public string MetadataPathFor(int scriptId, int sceneOrder)
        => Path.Combine(ImagesDirectory, $"script-{scriptId}", $"scene-{sceneOrder}.meta.json");
}
