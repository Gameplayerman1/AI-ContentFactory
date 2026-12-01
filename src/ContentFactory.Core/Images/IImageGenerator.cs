namespace ContentFactory.Core.Images;

public interface IImageGenerator
{
    /// <summary>
    /// Genera un'immagine PNG dai prompt già composti (<see cref="ImagePromptBuilder"/>) e la salva in
    /// <paramref name="outputPath"/> (percorso assoluto). I prompt vengono inviati così come sono: il generatore
    /// non aggiunge stili né negative prompt.
    /// Il file deve comparire al percorso finale solo a generazione completata (scrittura temporanea e rename).
    /// Il timeout per immagine include l'attesa nella coda del provider.
    /// </summary>
    /// <param name="prompt">Prompt positivo.</param>
    /// <param name="negativePrompt">Prompt negativo (può essere vuoto).</param>
    /// <param name="seed">Seed deterministico: a parità di seed e prompt una ripresa mantiene lo stile.</param>
    /// <exception cref="ImageGenerationException">Provider non raggiungibile, errore di generazione, risposta non valida o timeout.</exception>
    Task GenerateAsync(
        string prompt, string negativePrompt, long seed, string outputPath,
        CancellationToken cancellationToken = default);
}
