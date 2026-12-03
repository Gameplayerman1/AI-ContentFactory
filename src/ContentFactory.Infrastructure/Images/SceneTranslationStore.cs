using System.Text.Json;
using ContentFactory.Core.Images;

namespace ContentFactory.Infrastructure.Images;

/// <summary>
/// Legge e scrive il file delle traduzioni inglesi di uno script (<c>visual-descriptions.en.json</c>) nella cartella
/// delle immagini dello script. Solo file: nessun database. Scrittura atomica (file temporaneo e rename).
/// </summary>
public class SceneTranslationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ComfyUiOptions _options;

    public SceneTranslationStore(ComfyUiOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// Il file di uno script, oppure null se manca, non è interpretabile o ha un formato diverso
    /// (in tutti questi casi la traduzione va rifatta).
    /// </summary>
    public async Task<SceneTranslationFile?> ReadAsync(int scriptId, CancellationToken cancellationToken = default)
    {
        var path = _options.TranslationPathFor(scriptId);

        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = await File.ReadAllTextAsync(path, cancellationToken);
            var file = JsonSerializer.Deserialize<SceneTranslationFile>(json, JsonOptions);

            // I formati precedenti (versioni 1 e 2) non sono più validi: la traduzione va rifatta con lo schema v3.
            return file is { Version: SceneTranslationFile.CurrentVersion, Scenes: not null, Subjects: not null }
                   && !string.IsNullOrEmpty(file.SourceFingerprint)
                ? file
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <exception cref="ImageGenerationException">Il file non può essere scritto.</exception>
    public async Task SaveAsync(SceneTranslationFile file, CancellationToken cancellationToken = default)
    {
        var path = _options.TranslationPathFor(file.ScriptId);
        var tempPath = path + ".tmp";

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(file, JsonOptions), cancellationToken);
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageGenerationException(
                $"Impossibile salvare le traduzioni delle descrizioni: {ex.Message}", ex);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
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
}
