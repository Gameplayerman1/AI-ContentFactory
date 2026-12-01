using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContentFactory.Core.Images;

namespace ContentFactory.Infrastructure.Images;

public class ComfyUiImageGenerator : IImageGenerator
{
    private const string PositiveNode = "10";
    private const string NegativeNode = "11";
    private const string SeedNode = "12";
    private const string SizeNode = "13";
    private const string SaveNode = "7";
    private const int MaxErrorBodyLength = 300;

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] PngTrailer = { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

    private readonly HttpClient _http;
    private readonly ComfyUiOptions _options;
    private readonly string _clientId = Guid.NewGuid().ToString("N");

    public ComfyUiImageGenerator(HttpClient http, ComfyUiOptions options)
    {
        _http = http;
        _options = options;
    }

    public async Task GenerateAsync(
        string prompt, string negativePrompt, long seed, string outputPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new ImageGenerationException("Il prompt dell'immagine è vuoto.");
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ImageGenerationException("Percorso di output non valido.");
        }

        // Ripresa: un PNG completo e valido non viene mai rigenerato né sovrascritto.
        if (IsCompletePng(outputPath))
        {
            return;
        }

        var workflow = BuildWorkflow(prompt, negativePrompt, seed);
        var outputDirectory = Path.GetDirectoryName(outputPath)
                              ?? throw new ImageGenerationException("Percorso di output non valido.");
        var tempPath = outputPath + ".tmp";
        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var promptId = await SubmitAsync(workflow, linked.Token);
            var image = await WaitForImageAsync(promptId, linked.Token);
            var bytes = await DownloadAsync(image, linked.Token);

            if (!IsCompletePng(bytes))
            {
                throw new ImageGenerationException("ComfyUI ha restituito un file che non è un PNG completo.");
            }

            Directory.CreateDirectory(outputDirectory);
            await File.WriteAllBytesAsync(tempPath, bytes, linked.Token);
            File.Move(tempPath, outputPath, overwrite: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ImageGenerationException(
                $"Timeout: l'immagine non è stata generata entro {(int)timeout.TotalSeconds} secondi.");
        }
        catch (HttpRequestException ex)
        {
            throw new ImageGenerationException(
                $"Impossibile contattare ComfyUI su {_options.BaseUrl}. Verifica che sia in esecuzione.", ex);
        }
        catch (JsonException ex)
        {
            throw new ImageGenerationException("Risposta di ComfyUI non interpretabile.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageGenerationException($"Impossibile salvare l'immagine: {ex.Message}", ex);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    /// <summary>True se il file esiste ed è un PNG completo (firma iniziale e chunk IEND finale).</summary>
    public static bool IsCompletePng(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < PngSignature.Length + PngTrailer.Length)
            {
                return false;
            }

            var head = new byte[PngSignature.Length];
            stream.ReadExactly(head);

            stream.Seek(-PngTrailer.Length, SeekOrigin.End);
            var tail = new byte[PngTrailer.Length];
            stream.ReadExactly(tail);

            return head.AsSpan().SequenceEqual(PngSignature) && tail.AsSpan().SequenceEqual(PngTrailer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True se i byte sono un PNG completo (firma iniziale e chunk IEND finale).</summary>
    public static bool IsCompletePng(ReadOnlySpan<byte> data)
        => data.Length >= PngSignature.Length + PngTrailer.Length
           && data[..PngSignature.Length].SequenceEqual(PngSignature)
           && data[^PngTrailer.Length..].SequenceEqual(PngTrailer);

    // ---- Workflow ----

    // I prompt arrivano già composti (ImagePromptBuilder): qui non si aggiunge nulla.
    private JsonObject BuildWorkflow(string prompt, string? negativePrompt, long seed)
    {
        JsonNode? root;
        try
        {
            if (!File.Exists(_options.WorkflowPath))
            {
                throw new ImageGenerationException($"Workflow non trovato: \"{_options.WorkflowPath}\".");
            }

            root = JsonNode.Parse(File.ReadAllText(_options.WorkflowPath));
        }
        catch (JsonException ex)
        {
            throw new ImageGenerationException("Workflow non valido: JSON non interpretabile.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImageGenerationException($"Impossibile leggere il workflow: {ex.Message}", ex);
        }

        if (root is not JsonObject workflow)
        {
            throw new ImageGenerationException("Workflow non valido: atteso un oggetto JSON.");
        }

        if (workflow.ContainsKey("nodes") || workflow.ContainsKey("links"))
        {
            throw new ImageGenerationException(
                "Il workflow è in formato UI: serve l'export in formato API.");
        }

        var positive = GetInputs(workflow, PositiveNode, "CLIPTextEncode");
        var negative = GetInputs(workflow, NegativeNode, "CLIPTextEncode");
        var sampler = GetInputs(workflow, SeedNode, "KSampler");
        var latent = GetInputs(workflow, SizeNode, "EmptyLatentImage");

        positive["text"] = prompt.Trim();
        negative["text"] = negativePrompt?.Trim() ?? string.Empty;
        sampler["seed"] = seed & long.MaxValue;
        latent["width"] = _options.Width;
        latent["height"] = _options.Height;

        return workflow;
    }

    private static JsonObject GetInputs(JsonObject workflow, string nodeId, string expectedClass)
    {
        if (workflow[nodeId] is not JsonObject node)
        {
            throw new ImageGenerationException($"Workflow non valido: nodo {nodeId} ({expectedClass}) mancante.");
        }

        if (AsString(node["class_type"]) != expectedClass)
        {
            throw new ImageGenerationException(
                $"Workflow non valido: il nodo {nodeId} deve essere di tipo {expectedClass}.");
        }

        return node["inputs"] as JsonObject
               ?? throw new ImageGenerationException($"Workflow non valido: il nodo {nodeId} non ha \"inputs\".");
    }

    // ---- API ComfyUI ----

    private async Task<string> SubmitAsync(JsonObject workflow, CancellationToken ct)
    {
        var payload = new JsonObject { ["prompt"] = workflow, ["client_id"] = _clientId };

        using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(Url("prompt"), content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new ImageGenerationException(
                $"ComfyUI ha rifiutato il workflow ({(int)response.StatusCode}): {Truncate(body)}");
        }

        var promptId = AsString((JsonNode.Parse(body) as JsonObject)?["prompt_id"]);
        if (string.IsNullOrEmpty(promptId))
        {
            throw new ImageGenerationException("ComfyUI non ha restituito il prompt_id.");
        }

        return promptId;
    }

    private async Task<ComfyImage> WaitForImageAsync(string promptId, CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(1, _options.PollIntervalMilliseconds));

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            using var response = await _http.GetAsync(Url($"history/{Uri.EscapeDataString(promptId)}"), ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new ImageGenerationException(
                    $"ComfyUI ha risposto {(int)response.StatusCode} su /history: {Truncate(body)}");
            }

            // Finché il job è in coda o in esecuzione, /history non contiene ancora il prompt_id.
            if ((JsonNode.Parse(body) as JsonObject)?[promptId] is JsonObject entry)
            {
                var status = entry["status"] as JsonObject;
                var statusText = AsString(status?["status_str"]);

                if (statusText == "error")
                {
                    throw new ImageGenerationException(
                        "ComfyUI ha segnalato un errore di esecuzione: " + ExtractError(status));
                }

                var image = FindImage(entry["outputs"] as JsonObject);
                if (image is not null)
                {
                    return image;
                }

                if (statusText == "success" || IsTrue(status?["completed"]))
                {
                    throw new ImageGenerationException("ComfyUI ha completato il job senza produrre immagini.");
                }
            }

            await Task.Delay(interval, ct);
        }
    }

    private async Task<byte[]> DownloadAsync(ComfyImage image, CancellationToken ct)
    {
        var query =
            $"view?filename={Uri.EscapeDataString(image.Filename)}" +
            $"&subfolder={Uri.EscapeDataString(image.Subfolder)}" +
            $"&type={Uri.EscapeDataString(image.Type)}";

        using var response = await _http.GetAsync(Url(query), ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new ImageGenerationException(
                $"ComfyUI ha risposto {(int)response.StatusCode} scaricando l'immagine.");
        }

        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static ComfyImage? FindImage(JsonObject? outputs)
    {
        if (outputs is null)
        {
            return null;
        }

        // Prima il nodo SaveImage, poi gli altri.
        foreach (var (_, node) in outputs.OrderBy(kv => kv.Key == SaveNode ? 0 : 1))
        {
            if (node?["images"] is not JsonArray images)
            {
                continue;
            }

            foreach (var item in images)
            {
                var filename = AsString(item?["filename"]);
                var type = AsString(item?["type"]) ?? "output";

                if (!string.IsNullOrEmpty(filename) && type != "temp")
                {
                    return new ComfyImage(filename, AsString(item?["subfolder"]) ?? string.Empty, type);
                }
            }
        }

        return null;
    }

    private static string ExtractError(JsonObject? status)
    {
        if (status?["messages"] is JsonArray messages)
        {
            foreach (var message in messages)
            {
                if (message is JsonArray pair
                    && pair.Count >= 2
                    && AsString(pair[0]) == "execution_error"
                    && AsString(pair[1]?["exception_message"]) is { Length: > 0 } text)
                {
                    return Truncate(text);
                }
            }
        }

        return "errore sconosciuto.";
    }

    // ---- Utilità ----

    private Uri Url(string relative)
        => new(new Uri(_options.BaseUrl.TrimEnd('/') + "/"), relative);

    private static string? AsString(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool IsTrue(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static string Truncate(string value)
        => value.Length <= MaxErrorBodyLength ? value : value[..MaxErrorBodyLength] + "…";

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

    private sealed record ComfyImage(string Filename, string Subfolder, string Type);
}