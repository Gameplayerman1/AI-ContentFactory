using System.Text.Json;
using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;

namespace ContentFactory.Infrastructure.Images;

/// <summary>
/// Legge e scrive i metadati (<c>scene-{n}.meta.json</c>) accanto alle immagini di scena.
/// Solo file: nessun database. I metadati vengono scritti <b>dopo</b> il PNG, quindi un'interruzione lascia
/// al più un'immagine senza metadati (non verificabile), mai metadati senza immagine completa.
/// </summary>
public class SceneImageMetadataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ComfyUiOptions _options;
    private readonly TimeProvider _timeProvider;

    public SceneImageMetadataStore(ComfyUiOptions options, TimeProvider timeProvider)
    {
        _options = options;
        _timeProvider = timeProvider;
    }

    /// <summary>Impostazioni tecniche attuali che entrano nell'impronta di un'immagine.</summary>
    public static ImageGenerationSettings SettingsFrom(ComfyUiOptions options)
        => new(options.Width, options.Height, options.StylePromptSuffix, options.NegativePrompt);

    /// <summary>
    /// Registra come è stata generata l'immagine di una scena (il PNG deve esistere già).
    /// Scrittura atomica: file temporaneo e rename.
    /// </summary>
    /// <param name="description">Descrizione della scena da cui deriva il soggetto.</param>
    /// <param name="visual">Snapshot del profilo visivo usato (null = nessun profilo).</param>
    /// <param name="prompt">Prompt finale effettivamente inviato al generatore.</param>
    /// <param name="attempt">0 alla prima generazione; da aumentare a ogni rigenerazione.</param>
    /// <param name="englishDescription">Descrizione inglese effettivamente usata come soggetto del prompt (audit).</param>
    /// <param name="estimatedTokens">Stima dei token dell'intero prompt positivo (audit).</param>
    /// <param name="estimatedSceneTokens">Stima dei token della sola parte di scena del prompt positivo (audit).</param>
    /// <exception cref="ImageGenerationException">PNG mancante o metadati non scrivibili.</exception>
    public async Task<SceneImageRecord> SaveAsync(
        int scriptId, int sceneOrder, string description, VisualSnapshot? visual, ImagePrompt prompt,
        long seed, int attempt, string? englishDescription = null,
        int? estimatedTokens = null, int? estimatedSceneTokens = null, CancellationToken cancellationToken = default)
    {
        var imagePath = _options.OutputPathFor(scriptId, sceneOrder);
        var metadataPath = _options.MetadataPathFor(scriptId, sceneOrder);
        var tempPath = metadataPath + ".tmp";

        try
        {
            var image = new FileInfo(imagePath);
            if (!image.Exists)
            {
                throw new ImageGenerationException(
                    $"Impossibile salvare i metadati: l'immagine \"{imagePath}\" non esiste.");
            }

            var hashes = SceneImageFingerprint.Compute(description, visual, SettingsFrom(_options), prompt);

            var record = new SceneImageRecord(
                SceneImageRecord.CurrentVersion,
                SceneImageFingerprint.PipelineVersion,
                hashes.Fingerprint,
                hashes.Description,
                hashes.Profile,
                hashes.Settings,
                hashes.Prompt,
                prompt.Positive,
                prompt.Negative,
                visual?.ProfileName,
                seed,
                attempt,
                _timeProvider.GetUtcNow().UtcDateTime,
                image.Length,
                image.LastWriteTimeUtc,
                englishDescription,
                estimatedTokens,
                estimatedSceneTokens);

            await File.WriteAllTextAsync(
                tempPath, JsonSerializer.Serialize(record, JsonOptions), cancellationToken);
            File.Move(tempPath, metadataPath, overwrite: true);

            return record;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageGenerationException(
                $"Impossibile salvare i metadati dell'immagine: {ex.Message}", ex);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    /// Metadati di un'immagine, oppure null se il file manca, non è interpretabile o ha una versione diversa
    /// (in tutti questi casi l'immagine non è verificabile).
    /// </summary>
    public async Task<SceneImageRecord?> ReadAsync(
        int scriptId, int sceneOrder, CancellationToken cancellationToken = default)
    {
        var path = _options.MetadataPathFor(scriptId, sceneOrder);

        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = await File.ReadAllTextAsync(path, cancellationToken);
            var record = JsonSerializer.Deserialize<SceneImageRecord>(json, JsonOptions);

            return IsUsable(record) ? record : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // Un file manomesso o scritto da un'altra versione non deve passare per valido: servono versione, impronte
    // e i dati del PNG a cui si riferisce (i campi mancanti nel JSON arriverebbero altrimenti come valori vuoti).
    private static bool IsUsable(SceneImageRecord? record)
        => record is { Version: SceneImageRecord.CurrentVersion, PipelineVersion: > 0, ImageLength: > 0 }
           && !string.IsNullOrEmpty(record.Fingerprint)
           && !string.IsNullOrEmpty(record.DescriptionHash)
           && !string.IsNullOrEmpty(record.ProfileHash)
           && !string.IsNullOrEmpty(record.SettingsHash)
           && !string.IsNullOrEmpty(record.PromptHash)
           && record.GeneratedAtUtc != default
           && record.ImageLastWriteUtc != default;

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
