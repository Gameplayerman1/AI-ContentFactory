using System.Globalization;
using System.Text;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;
using ContentFactory.Infrastructure.Images;
using Microsoft.Extensions.Logging;

namespace ContentFactory.Infrastructure.Video;

public class FfmpegVideoRenderer : IVideoRenderer
{
    private const int MaxTextLength = 300;
    private const int MaxLineLength = 26;
    private const double PaddingSeconds = 0.4;

    private static readonly string[] Colors = { "0x1e293b", "0x1e3a5f", "0x3b1e5f", "0x1e5f4a" };

    private readonly VideoOptions _options;
    private readonly ComfyUiOptions _imageOptions;
    private readonly ILogger<FfmpegVideoRenderer> _logger;

    public FfmpegVideoRenderer(
        VideoOptions options, ComfyUiOptions imageOptions, ILogger<FfmpegVideoRenderer> logger)
    {
        _options = options;
        _imageOptions = imageOptions;
        _logger = logger;
    }

    public async Task RenderAsync(Script script, string outputPath, CancellationToken cancellationToken = default)
    {
        if (script.Scenes.Count == 0)
        {
            throw new VideoRenderException("Lo script non ha scene.");
        }

        EnsureToolsExist();

        var outputDirectory = Path.GetDirectoryName(outputPath)
                              ?? throw new VideoRenderException("Percorso di output non valido.");
        Directory.CreateDirectory(outputDirectory);

        var workDirectory = Path.Combine(outputDirectory, "work-" + Guid.NewGuid().ToString("N"));
        var tempOutput = outputPath + ".tmp";
        Directory.CreateDirectory(workDirectory);

        try
        {
            var clips = new List<string>();
            foreach (var scene in script.Scenes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                clips.Add(await RenderSceneAsync(script.Id, scene, workDirectory, cancellationToken));
            }

            await File.WriteAllLinesAsync(
                Path.Combine(workDirectory, "clips.txt"), clips.Select(c => $"file '{c}'"), cancellationToken);

            await RunFfmpegAsync(BuildConcatArguments("clips.txt", tempOutput), workDirectory, cancellationToken);

            // Il file compare al percorso finale solo a render completato.
            File.Move(tempOutput, outputPath, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempOutput);
            TryDeleteDirectory(workDirectory);
        }
    }

    private async Task<string> RenderSceneAsync(int scriptId, Scene scene, string workDirectory, CancellationToken ct)
    {
        var n = scene.Order;
        var wavName = $"scene-{n}.wav";
        var textName = $"scene-{n}.txt";
        var clipName = $"clip-{n}.mp4";
        var wavPath = Path.Combine(workDirectory, wavName);

        // 1. Voce (Piper): testo su stdin, WAV su file.
        await ProcessRunner.RunAsync(
            _options.PiperPath,
            new[] { "--model", _options.VoiceModelPath, "--config", _options.VoiceConfigPath, "--output_file", wavPath },
            scene.Narration + Environment.NewLine,
            workingDirectory: null,
            Timeout,
            ct);

        if (!File.Exists(wavPath))
        {
            throw new VideoRenderException($"Piper non ha prodotto l'audio della scena {n}.");
        }

        // 2. Durata reale dell'audio.
        var probe = await ProcessRunner.RunAsync(
            _options.FfprobePath,
            new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", wavPath },
            null, null, Timeout, ct);

        if (!double.TryParse(probe.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var audioSeconds)
            || audioSeconds <= 0)
        {
            throw new VideoRenderException($"Durata audio non valida per la scena {n}: \"{probe.Trim()}\".");
        }

        // 3. Immagine ComfyUI se presente e completa, altrimenti sfondo con testo.
        string? image = null;
        var imagePath = Path.GetFullPath(_imageOptions.OutputPathFor(scriptId, n));

        if (ComfyUiImageGenerator.IsCompletePng(imagePath))
        {
            image = imagePath;
        }
        else
        {
            _logger.LogWarning(
                "Script {ScriptId}, scena {Order}: immagine non disponibile ({Path}), uso lo sfondo con testo.",
                scriptId, n, imagePath);

            await File.WriteAllTextAsync(
                Path.Combine(workDirectory, textName),
                WrapText(scene.VisualDescription),
                new UTF8Encoding(false),
                ct);
        }

        var args = BuildSceneClipArguments(
            image, wavName, textName, clipName, audioSeconds + PaddingSeconds,
            _options.FontPath, Colors[(n - 1) % Colors.Length]);

        await RunFfmpegAsync(args, workDirectory, ct);
        return clipName;
    }

    private Task RunFfmpegAsync(IEnumerable<string> args, string workDirectory, CancellationToken ct)
        => ProcessRunner.RunAsync(_options.FfmpegPath, args, null, workDirectory, Timeout, ct);

    private TimeSpan Timeout => TimeSpan.FromSeconds(Math.Max(1, _options.ProcessTimeoutSeconds));

    private void EnsureToolsExist()
    {
        var required = new (string Label, string Path)[]
        {
            ("Piper", _options.PiperPath),
            ("modello vocale", _options.VoiceModelPath),
            ("configurazione vocale", _options.VoiceConfigPath),
            ("FFmpeg", _options.FfmpegPath),
            ("FFprobe", _options.FfprobePath)
        };

        foreach (var (label, path) in required)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                throw new VideoRenderException($"{label} non trovato: \"{path}\". Controlla la sezione Video di appsettings.json.");
            }
        }
    }

    // ---- Argomenti FFmpeg (pubblici per i test) ----

    /// <summary>Clip verticale 1080x1920: sfondo a tinta unita, testo centrato, audio con coda di silenzio.</summary>
    public static List<string> BuildClipArguments(
        string wavName, string textFileName, string clipName, double seconds, string fontPath, string colorHex)
    {
        var filter =
            $"drawtext=fontfile='{EscapeFilterPath(fontPath)}':textfile={textFileName}" +
            ":fontcolor=white:fontsize=56:line_spacing=14:x=(w-text_w)/2:y=(h-text_h)/2";

        return new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", $"color=c={colorHex}:s=1080x1920:r=30",
            "-i", wavName,
            "-vf", filter,
            "-af", "apad",
            "-t", seconds.ToString("0.###", CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-r", "30",
            "-c:a", "aac", "-b:a", "128k", "-ar", "44100", "-ac", "2",
            clipName
        };
    }

    /// <summary>Con immagine usa il clip a immagine, altrimenti lo sfondo con testo (comportamento precedente).</summary>
    public static List<string> BuildSceneClipArguments(
        string? imagePath, string wavName, string textFileName, string clipName, double seconds,
        string fontPath, string colorHex)
        => imagePath is null
            ? BuildClipArguments(wavName, textFileName, clipName, seconds, fontPath, colorHex)
            : BuildImageClipArguments(imagePath, wavName, clipName, seconds);

    /// <summary>Clip verticale 1080x1920 da immagine fissa (scala e crop), senza testo, con audio e coda di silenzio.</summary>
    public static List<string> BuildImageClipArguments(
        string imagePath, string wavName, string clipName, double seconds)
        => new()
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-loop", "1", "-framerate", "30", "-i", imagePath,
            "-i", wavName,
            "-vf", "scale=1080:1920:force_original_aspect_ratio=increase,crop=1080:1920,setsar=1,format=yuv420p",
            "-af", "apad",
            "-t", seconds.ToString("0.###", CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-r", "30",
            "-c:a", "aac", "-b:a", "128k", "-ar", "44100", "-ac", "2",
            clipName
        };

    /// <summary>Unisce i clip in un unico MP4 H.264/AAC.</summary>
    public static List<string> BuildConcatArguments(string listFileName, string outputPath)
        => new()
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "concat", "-i", listFileName,
            "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k",
            "-movflags", "+faststart",
            "-f", "mp4",
            outputPath
        };

    /// <summary>Percorso utilizzabile in un filtro FFmpeg: slash normali e due punti con escape.</summary>
    public static string EscapeFilterPath(string path)
        => path.Replace('\\', '/').Replace(":", "\\:");

    /// <summary>A capo automatico (drawtext non lo fa) e troncamento del testo troppo lungo.</summary>
    public static string WrapText(string text, int maxLineLength = MaxLineLength)
    {
        var clean = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > MaxTextLength)
        {
            clean = clean[..MaxTextLength].TrimEnd() + "…";
        }

        var lines = new List<string>();
        var current = new StringBuilder();

        foreach (var word in clean.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word;
            while (w.Length > maxLineLength)
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                lines.Add(w[..maxLineLength]);
                w = w[maxLineLength..];
            }

            if (current.Length > 0 && current.Length + 1 + w.Length > maxLineLength)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(w);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return string.Join('\n', lines);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pulizia best effort.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pulizia best effort.
        }
    }
}