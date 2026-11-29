using ContentFactory.Core.Scripting;

namespace ContentFactory.Core.Video;

public interface IVideoRenderer
{
    /// <summary>
    /// Genera il video MP4 verticale dello script (con le sue scene) in <paramref name="outputPath"/> (percorso assoluto).
    /// Il file deve comparire al percorso finale solo a render completato.
    /// </summary>
    /// <exception cref="VideoRenderException">Strumento mancante, errore di elaborazione o timeout.</exception>
    Task RenderAsync(Script script, string outputPath, CancellationToken cancellationToken = default);
}