namespace ContentFactory.Core.Images;

public interface IImageGenerator
{
    /// <summary>
    /// Genera un'immagine PNG dal prompt e la salva in <paramref name="outputPath"/> (percorso assoluto).
    /// Il file deve comparire al percorso finale solo a generazione completata (scrittura temporanea e rename).
    /// Il timeout per immagine include l'attesa nella coda del provider.
    /// </summary>
    /// <param name="seed">Seed deterministico: a parità di seed e prompt una ripresa mantiene lo stile.</param>
    /// <exception cref="ImageGenerationException">Provider non raggiungibile, errore di generazione, risposta non valida o timeout.</exception>
    Task GenerateAsync(string prompt, long seed, string outputPath, CancellationToken cancellationToken = default);
}