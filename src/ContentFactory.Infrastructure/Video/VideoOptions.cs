namespace ContentFactory.Infrastructure.Video;

public class VideoOptions
{
    public string PiperPath { get; set; } = string.Empty;
    public string VoiceModelPath { get; set; } = string.Empty;
    public string VoiceConfigPath { get; set; } = string.Empty;
    public string FfmpegPath { get; set; } = string.Empty;
    public string FfprobePath { get; set; } = string.Empty;
    public string FontPath { get; set; } = "C:/Windows/Fonts/arial.ttf";
    public string OutputDirectory { get; set; } = string.Empty;
    public int ProcessTimeoutSeconds { get; set; } = 300;

    /// <summary>Percorso deterministico del video di un job.</summary>
    public string OutputPathFor(int jobId) => Path.Combine(OutputDirectory, $"video-{jobId}.mp4");
}