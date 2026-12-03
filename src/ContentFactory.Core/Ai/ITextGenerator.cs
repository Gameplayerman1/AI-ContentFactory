namespace ContentFactory.Core.Ai;

public interface ITextGenerator
{
    /// <summary>Genera un testo JSON conforme allo schema indicato.</summary>
    /// <param name="options">Parametri specifici della richiesta; se nulli si usano i default del provider.</param>
    /// <exception cref="TextGenerationException">Provider non raggiungibile, timeout o risposta inutilizzabile.</exception>
    Task<string> GenerateJsonAsync(
        string systemPrompt, string userPrompt, string jsonSchema, CancellationToken cancellationToken = default,
        TextGenerationOptions? options = null);
}
