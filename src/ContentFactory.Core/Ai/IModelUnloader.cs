namespace ContentFactory.Core.Ai;

/// <summary>
/// Scarica dalla memoria il modello di testo, se il provider lo permette. Serve a liberare la memoria video
/// prima di passare a un altro carico (per esempio la generazione di immagini sulla stessa scheda).
/// </summary>
public interface IModelUnloader
{
    /// <exception cref="TextGenerationException">Provider non raggiungibile o risposta di errore.</exception>
    Task UnloadAsync(CancellationToken cancellationToken = default);
}
