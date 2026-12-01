using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ContentFactory.Core.Images;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

public sealed class ComfyUiImageGeneratorTests : IDisposable
{
    private const string FullWorkflow = """
        {
          "7":  { "class_type": "SaveImage", "inputs": { "filename_prefix": "sdxl_simple", "images": ["14", 0] } },
          "10": { "class_type": "CLIPTextEncode", "inputs": { "text": "orso", "clip": ["15", 1] } },
          "11": { "class_type": "CLIPTextEncode", "inputs": { "text": "neg", "clip": ["15", 1] } },
          "12": { "class_type": "KSampler", "inputs": { "seed": 1, "steps": 25, "cfg": 7, "sampler_name": "dpmpp_2m",
                  "scheduler": "karras", "denoise": 1, "model": ["15", 0], "positive": ["10", 0],
                  "negative": ["11", 0], "latent_image": ["13", 0] } },
          "13": { "class_type": "EmptyLatentImage", "inputs": { "width": 1024, "height": 1024, "batch_size": 1 } }
        }
        """;

    private const string HistoryDone = """
        { "abc": { "status": { "status_str": "success", "completed": true, "messages": [] },
                   "outputs": { "7": { "images": [ { "filename": "sdxl_simple_00001_.png", "subfolder": "", "type": "output" } ] } } } }
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cf-comfy-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ComfyUiOptions _options;
    private readonly string _outputPath;

    public ComfyUiImageGeneratorTests()
    {
        Directory.CreateDirectory(_dir);
        WriteWorkflow();

        _options = new ComfyUiOptions
        {
            BaseUrl = "http://comfy.test:8188",
            WorkflowPath = Path.Combine(_dir, "workflow.json"),
            ImagesDirectory = Path.Combine(_dir, "images"),
            NegativePrompt = "negativo di test",
            StylePromptSuffix = string.Empty,
            TimeoutSeconds = 5,
            PollIntervalMilliseconds = 1
        };

        _outputPath = _options.OutputPathFor(1, 1);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- Successo ----

    [Fact]
    public async Task Generate_Success_SendsConfiguredWorkflowAndSavesPng()
    {
        var png = ValidPng();
        var handler = SuccessHandler(pendingPolls: 2, png);

        await Create(handler).GenerateAsync("prompt di scena", "negativo di test", 123456789012L, _outputPath);

        Assert.Equal(png, await File.ReadAllBytesAsync(_outputPath));
        Assert.False(File.Exists(_outputPath + ".tmp"));

        var post = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
        var sent = JsonNode.Parse(post.Body!)!["prompt"]!;
        Assert.Equal("prompt di scena", sent["10"]!["inputs"]!["text"]!.GetValue<string>());
        Assert.Equal("negativo di test", sent["11"]!["inputs"]!["text"]!.GetValue<string>());
        Assert.Equal(123456789012L, sent["12"]!["inputs"]!["seed"]!.GetValue<long>());
        Assert.Equal(832, sent["13"]!["inputs"]!["width"]!.GetValue<int>());
        Assert.Equal(1472, sent["13"]!["inputs"]!["height"]!.GetValue<int>());
        // Gli altri parametri del workflow restano quelli originali.
        Assert.Equal(25, sent["12"]!["inputs"]!["steps"]!.GetValue<int>());

        // Polling finché il job non compare in /history (2 attese + 1 risposta completa).
        Assert.Equal(3, handler.Requests.Count(r => r.PathAndQuery == "/history/abc"));

        var view = Assert.Single(handler.Requests, r => r.PathAndQuery.StartsWith("/view?"));
        Assert.Contains("filename=sdxl_simple_00001_.png", view.PathAndQuery);
        Assert.Contains("type=output", view.PathAndQuery);
    }

    [Fact]
    public async Task Generate_SendsPromptsAsGiven_IgnoringStyleSuffixAndNegativeFromOptions()
    {
        // Stile e negative prompt sono composti da ImagePromptBuilder: il generatore non aggiunge nulla.
        _options.StylePromptSuffix = "suffisso da non aggiungere";
        _options.NegativePrompt = "negativo di configurazione da non usare";
        var handler = SuccessHandler();

        await Create(handler).GenerateAsync("  soggetto, stile  ", "  negativo scelto  ", 5, _outputPath);

        var sent = JsonNode.Parse(Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post).Body!)!["prompt"]!;
        Assert.Equal("soggetto, stile", sent["10"]!["inputs"]!["text"]!.GetValue<string>());
        Assert.Equal("negativo scelto", sent["11"]!["inputs"]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Generate_EmptyNegativePrompt_IsSentEmpty()
    {
        var handler = SuccessHandler();

        await Create(handler).GenerateAsync("soggetto", string.Empty, 5, _outputPath);

        var sent = JsonNode.Parse(Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post).Body!)!["prompt"]!;
        Assert.Equal(string.Empty, sent["11"]!["inputs"]!["text"]!.GetValue<string>());
    }

    // ---- Ripresa ----

    [Fact]
    public async Task Generate_ExistingValidPng_IsNotRegeneratedNorOverwritten()
    {
        var existing = ValidPng(fill: 9);
        Directory.CreateDirectory(Path.GetDirectoryName(_outputPath)!);
        await File.WriteAllBytesAsync(_outputPath, existing);
        var handler = SuccessHandler();

        await Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath);

        Assert.Empty(handler.Requests);
        Assert.Equal(existing, await File.ReadAllBytesAsync(_outputPath));
    }

    [Fact]
    public async Task Generate_ExistingTruncatedFile_IsRegenerated()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_outputPath)!);
        await File.WriteAllBytesAsync(_outputPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
        var fresh = ValidPng(fill: 5);

        await Create(SuccessHandler(image: fresh)).GenerateAsync("prompt", "negativo", 1, _outputPath);

        Assert.Equal(fresh, await File.ReadAllBytesAsync(_outputPath));
    }

    // ---- Errori ----

    [Fact]
    public async Task Generate_PromptRejectedByComfyUi_ThrowsAndSavesNothing()
    {
        var handler = new FakeHttpMessageHandler(_ => Text(HttpStatusCode.BadRequest, """{"error":"prompt non valido"}"""));

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("400", ex.Message);
        Assert.False(File.Exists(_outputPath));
    }

    [Fact]
    public async Task Generate_ComfyUiUnreachable_ThrowsImageGenerationException()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new HttpRequestException("connessione rifiutata"));

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("ComfyUI", ex.Message);
        Assert.False(File.Exists(_outputPath));
    }

    [Fact]
    public async Task Generate_ExecutionErrorInHistory_ThrowsWithComfyUiMessage()
    {
        const string history = """
            { "abc": { "status": { "status_str": "error", "completed": false,
                        "messages": [ ["execution_start", {}], ["execution_error", { "exception_message": "CUDA out of memory" }] ] },
                       "outputs": {} } }
            """;
        var handler = HistoryHandler(history);

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("CUDA out of memory", ex.Message);
        Assert.False(File.Exists(_outputPath));
    }

    [Fact]
    public async Task Generate_CompletedWithoutImages_ThrowsMissingOutput()
    {
        const string history = """{ "abc": { "status": { "status_str": "success", "completed": true }, "outputs": {} } }""";
        var handler = HistoryHandler(history);

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("senza produrre immagini", ex.Message);
        Assert.False(File.Exists(_outputPath));
    }

    [Fact]
    public async Task Generate_DownloadedFileIsNotPng_ThrowsAndLeavesNoFiles()
    {
        var handler = SuccessHandler(image: new byte[] { 1, 2, 3 });

        await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.False(File.Exists(_outputPath));
        Assert.False(File.Exists(_outputPath + ".tmp"));
    }

    [Fact]
    public async Task Generate_JobNeverCompletes_ThrowsTimeout()
    {
        _options.TimeoutSeconds = 1;
        var handler = HistoryHandler("{}");

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("Timeout", ex.Message);
        Assert.False(File.Exists(_outputPath));
    }

    [Fact]
    public async Task Generate_CancelledByCaller_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(SuccessHandler()).GenerateAsync("prompt", "negativo", 1, _outputPath, cts.Token));

        Assert.False(File.Exists(_outputPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Generate_EmptyPrompt_Throws(string prompt)
    {
        var handler = SuccessHandler();

        await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync(prompt, "negativo", 1, _outputPath));

        Assert.Empty(handler.Requests);
    }

    // ---- Workflow non valido (nessuna chiamata HTTP) ----

    [Fact]
    public async Task Generate_WorkflowFileMissing_ThrowsWithoutHttpCalls()
    {
        _options.WorkflowPath = Path.Combine(_dir, "non-esiste.json");
        var handler = SuccessHandler();

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("non trovato", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Generate_WorkflowInUiFormat_ThrowsWithoutHttpCalls()
    {
        await File.WriteAllTextAsync(_options.WorkflowPath, """{ "nodes": [], "links": [] }""");
        var handler = SuccessHandler();

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains("formato UI", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("11")]
    [InlineData("12")]
    [InlineData("13")]
    public async Task Generate_WorkflowMissingRequiredNode_ThrowsWithoutHttpCalls(string nodeId)
    {
        WriteWorkflow(omitNode: nodeId);
        var handler = SuccessHandler();

        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => Create(handler).GenerateAsync("prompt", "negativo", 1, _outputPath));

        Assert.Contains($"nodo {nodeId}", ex.Message);
        Assert.Empty(handler.Requests);
    }

    // ---- Helper ----

    private ComfyUiImageGenerator Create(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler), _options);

    private void WriteWorkflow(string? omitNode = null)
    {
        var workflow = JsonNode.Parse(FullWorkflow)!.AsObject();
        if (omitNode is not null)
        {
            workflow.Remove(omitNode);
        }

        File.WriteAllText(Path.Combine(_dir, "workflow.json"), workflow.ToJsonString());
    }

    private static FakeHttpMessageHandler SuccessHandler(int pendingPolls = 0, byte[]? image = null)
    {
        var polls = 0;

        return new FakeHttpMessageHandler(r =>
        {
            if (r.Method == HttpMethod.Post && r.PathAndQuery == "/prompt")
            {
                return Text(HttpStatusCode.OK, """{"prompt_id":"abc","number":1,"node_errors":{}}""");
            }

            if (r.PathAndQuery == "/history/abc")
            {
                return Text(HttpStatusCode.OK, polls++ < pendingPolls ? "{}" : HistoryDone);
            }

            if (r.PathAndQuery.StartsWith("/view?", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(image ?? ValidPng()) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
    }

    // Accetta il prompt e risponde a /history sempre con lo stesso contenuto.
    private static FakeHttpMessageHandler HistoryHandler(string historyBody)
        => new(r =>
        {
            if (r.Method == HttpMethod.Post && r.PathAndQuery == "/prompt")
            {
                return Text(HttpStatusCode.OK, """{"prompt_id":"abc"}""");
            }

            return r.PathAndQuery == "/history/abc"
                ? Text(HttpStatusCode.OK, historyBody)
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

    private static HttpResponseMessage Text(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static byte[] ValidPng(byte fill = 1, int bodyLength = 16)
    {
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var trailer = new byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

        return signature.Concat(Enumerable.Repeat(fill, bodyLength)).Concat(trailer).ToArray();
    }
}