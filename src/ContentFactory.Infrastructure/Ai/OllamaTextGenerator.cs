using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContentFactory.Core.Ai;

namespace ContentFactory.Infrastructure.Ai;

public class OllamaTextGenerator : ITextGenerator, IModelUnloader
{
    private const int MaxErrorBodyLength = 300;

    private readonly HttpClient _http;
    private readonly OllamaOptions _options;

    public OllamaTextGenerator(HttpClient http, OllamaOptions options)
    {
        _http = http;
        _options = options;
    }

    public async Task<string> GenerateJsonAsync(
        string systemPrompt, string userPrompt, string jsonSchema, CancellationToken cancellationToken = default,
        TextGenerationOptions? options = null)
    {
        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = userPrompt }),
            ["stream"] = false,
            // Qwen3: disattiva il ragionamento, così la risposta è solo il JSON richiesto.
            ["think"] = false,
            // Output vincolato allo schema JSON.
            ["format"] = JsonNode.Parse(jsonSchema)
        };

        // Solo i parametri esplicitamente richiesti: senza opzioni il corpo resta quello di sempre.
        if (BuildOptions(options) is { } ollamaOptions)
        {
            body["options"] = ollamaOptions;
        }

        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync("api/chat", content, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new TextGenerationException(
                    $"Ollama ha risposto {(int)response.StatusCode}: {Truncate(text)}");
            }

            return ExtractContent(text);
        }
        catch (HttpRequestException ex)
        {
            throw new TextGenerationException(
                $"Impossibile contattare Ollama su {_http.BaseAddress}. Verifica che sia in esecuzione.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TextGenerationException(
                $"Timeout: Ollama non ha risposto entro {_options.TimeoutSeconds} secondi.", ex);
        }
        catch (JsonException ex)
        {
            throw new TextGenerationException("La risposta di Ollama non è interpretabile.", ex);
        }
    }

    /// <summary>
    /// Scarica il modello dalla memoria: una richiesta di generazione senza prompt e con <c>keep_alive: 0</c>
    /// (comportamento documentato di Ollama).
    /// </summary>
    public async Task UnloadAsync(CancellationToken cancellationToken = default)
    {
        var body = new JsonObject { ["model"] = _options.Model, ["keep_alive"] = 0 };

        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync("api/generate", content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new TextGenerationException(
                    $"Ollama ha risposto {(int)response.StatusCode} scaricando il modello: {Truncate(text)}");
            }
        }
        catch (HttpRequestException ex)
        {
            throw new TextGenerationException(
                $"Impossibile contattare Ollama su {_http.BaseAddress} per scaricare il modello.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TextGenerationException(
                $"Timeout: Ollama non ha risposto entro {_options.TimeoutSeconds} secondi allo scaricamento del modello.", ex);
        }
    }

    private static JsonObject? BuildOptions(TextGenerationOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        var result = new JsonObject();
        if (options.NumCtx is { } numCtx)
        {
            result["num_ctx"] = numCtx;
        }

        if (options.Temperature is { } temperature)
        {
            result["temperature"] = temperature;
        }

        if (options.Seed is { } seed)
        {
            result["seed"] = seed;
        }

        return result.Count > 0 ? result : null;
    }

    private static string ExtractContent(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        var root = doc.RootElement;

        if (root.TryGetProperty("done_reason", out var reason) && reason.GetString() == "length")
        {
            throw new TextGenerationException("La risposta del modello è stata troncata. Riprova.");
        }

        if (root.TryGetProperty("message", out var message)
            && message.TryGetProperty("content", out var content)
            && content.GetString() is { Length: > 0 } text)
        {
            return text;
        }

        throw new TextGenerationException("Ollama ha restituito una risposta vuota.");
    }

    private static string Truncate(string value)
        => value.Length <= MaxErrorBodyLength ? value : value[..MaxErrorBodyLength] + "…";
}