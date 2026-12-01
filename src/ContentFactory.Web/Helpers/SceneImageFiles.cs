using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Images;

namespace ContentFactory.Web.Helpers;

/// <summary>
/// Accesso in sola lettura alle immagini di scena già generate (<c>script-{id}/scene-{n}.png</c>).
/// I percorsi derivano esclusivamente da id e ordine interi, mai da testo fornito dall'utente,
/// e vengono comunque verificati contro la cartella configurata.
/// </summary>
public static class SceneImageFiles
{
    /// <summary>
    /// Percorso assoluto dell'immagine di una scena, oppure null se id o ordine non sono validi,
    /// la cartella delle immagini non è configurata o il percorso uscirebbe da essa.
    /// Non verifica che il file esista.
    /// </summary>
    public static string? TryGetPath(ComfyUiOptions options, int scriptId, int order)
    {
        if (scriptId <= 0 || order <= 0 || string.IsNullOrWhiteSpace(options.ImagesDirectory))
        {
            return null;
        }

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.ImagesDirectory));
            var full = Path.GetFullPath(options.OutputPathFor(scriptId, order));

            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            return full.StartsWith(root + Path.DirectorySeparatorChar, comparison) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Scene dello script che hanno già un PNG completo, con la data (UTC) dell'ultima scrittura del file.
    /// Un file mancante, parziale o non valido non compare nell'elenco.
    /// </summary>
    public static IReadOnlyDictionary<int, DateTime> GetGenerated(ComfyUiOptions options, Script script)
    {
        var result = new Dictionary<int, DateTime>();

        foreach (var scene in script.Scenes)
        {
            var path = TryGetPath(options, script.Id, scene.Order);

            if (path is not null && ComfyUiImageGenerator.IsCompletePng(path))
            {
                result[scene.Order] = File.GetLastWriteTimeUtc(path);
            }
        }

        return result;
    }
}
