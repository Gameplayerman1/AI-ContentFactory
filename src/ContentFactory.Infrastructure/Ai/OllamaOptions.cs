namespace ContentFactory.Infrastructure.Ai;

public class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen3:8b";
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Dopo la traduzione delle descrizioni delle scene, scarica il modello da Ollama prima di usare ComfyUI,
    /// così i due modelli non restano insieme nella memoria della scheda video.
    /// </summary>
    public bool UnloadAfterImageTranslation { get; set; } = true;
}
