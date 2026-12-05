using System.Net;
using System.Text.Json.Nodes;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Images;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

/// <summary>
/// Parametri per richiesta di <see cref="ITextGenerator"/>: arrivano a Ollama solo se richiesti, e gli altri servizi
/// che usano il generatore restano ai default.
/// </summary>
public class TextGenerationOptionsTests
{
    private const string Schema = "{\"type\":\"object\"}";

    private static (OllamaTextGenerator Generator, FakeHttpMessageHandler Handler) Create()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"message\":{\"role\":\"assistant\",\"content\":\"{}\"},\"done\":true,\"done_reason\":\"stop\"}")
        });

        var generator = new OllamaTextGenerator(
            new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434/") },
            new OllamaOptions { Model = "qwen3:8b", TimeoutSeconds = 5 });

        return (generator, handler);
    }

    private static JsonObject BodyOf(FakeHttpMessageHandler handler)
        => JsonNode.Parse(Assert.Single(handler.Requests).Body!)!.AsObject();

    // ---- Corpo HTTP verso Ollama ----

    [Fact]
    public async Task Ollama_WithoutOptions_SendsTheSameBodyAsBefore_NoOptionsKey()
    {
        var (generator, handler) = Create();

        await generator.GenerateJsonAsync("sistema", "utente", Schema);

        var body = BodyOf(handler);
        Assert.Equal("qwen3:8b", body["model"]!.GetValue<string>());
        Assert.False(body["stream"]!.GetValue<bool>());
        Assert.False(body["think"]!.GetValue<bool>());
        Assert.NotNull(body["format"]);
        Assert.Equal(new[] { "model", "messages", "stream", "think", "format" }, body.Select(p => p.Key).ToArray());
        Assert.Null(body["options"]);
    }

    [Fact]
    public async Task Ollama_WithScriptOptions_SendsNumCtxAndTemperatureInOptions()
    {
        var (generator, handler) = Create();

        await generator.GenerateJsonAsync("sistema", "utente", Schema, default, ScriptGenerationService.GenerationOptions);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/chat", request.PathAndQuery);
        var options = JsonNode.Parse(request.Body!)!["options"]!.AsObject();
        Assert.Equal(8192, options["num_ctx"]!.GetValue<int>());
        Assert.Equal(0.4, options["temperature"]!.GetValue<double>());
        Assert.Null(options["seed"]);
        Assert.Equal(2, options.Count);
    }

    [Fact]
    public async Task Ollama_OnlyTheRequestedOptionsAreSent()
    {
        var (generator, handler) = Create();

        await generator.GenerateJsonAsync("s", "u", Schema, default, new TextGenerationOptions(Temperature: 0.1));

        var options = BodyOf(handler)["options"]!.AsObject();
        Assert.Equal(0.1, options["temperature"]!.GetValue<double>());
        Assert.Null(options["num_ctx"]);
        Assert.Null(options["seed"]);
    }

    [Fact]
    public async Task Ollama_SeedIsSentOnlyWhenExplicitlyRequested()
    {
        var (generator, handler) = Create();

        await generator.GenerateJsonAsync("s", "u", Schema, default, new TextGenerationOptions(Seed: 42));

        Assert.Equal(42, BodyOf(handler)["options"]!["seed"]!.GetValue<int>());
    }

    [Fact]
    public async Task Ollama_EmptyOptions_AreTreatedAsNoOptions()
    {
        var (generator, handler) = Create();

        await generator.GenerateJsonAsync("s", "u", Schema, default, new TextGenerationOptions());

        Assert.Null(BodyOf(handler)["options"]);
    }

    [Fact]
    public async Task Ollama_OptionsDoNotChangeTheRestOfTheBody()
    {
        var (plain, plainHandler) = Create();
        var (tuned, tunedHandler) = Create();

        await plain.GenerateJsonAsync("sistema", "utente", Schema);
        await tuned.GenerateJsonAsync("sistema", "utente", Schema, default, ScriptGenerationService.GenerationOptions);

        var a = BodyOf(plainHandler);
        var b = BodyOf(tunedHandler);
        foreach (var key in new[] { "model", "messages", "stream", "think", "format" })
        {
            Assert.Equal(a[key]!.ToJsonString(), b[key]!.ToJsonString());
        }
    }

    // ---- Valori della configurazione degli script ----

    [Fact]
    public void ScriptGenerationOptions_AreTheAgreedOnes()
    {
        var options = ScriptGenerationService.GenerationOptions;

        Assert.Equal(8192, options.NumCtx);
        Assert.Equal(0.4, options.Temperature);
        Assert.Null(options.Seed);
    }

    [Fact]
    public void Options_DefaultsMeanProviderDefaults()
    {
        var options = new TextGenerationOptions();

        Assert.Null(options.NumCtx);
        Assert.Null(options.Temperature);
        Assert.Null(options.Seed);
    }

    // ---- Altri servizi: nessuna opzione ----

    [Fact]
    public async Task IdeaGeneration_DoesNotPassOptions()
    {
        var channels = new FakeChannelStore();
        var time = new TestTimeProvider(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
        var generator = new FakeTextGenerator { Response = "{\"ideas\":[{\"title\":\"A\",\"description\":\"B\"}]}" };
        var channel = channels.AddChannel("Canale");
        var service = new IdeaGenerationService(
            generator,
            new ChannelService(channels, new FakeGenerationFormatStore(), time),
            new IdeaService(new FakeIdeaStore(), channels, time));

        await service.ProposeAsync(channel.Id, 1, null);

        Assert.Equal(1, generator.Calls);
        Assert.Null(generator.LastOptions);
    }

    [Fact]
    public async Task SceneTranslation_DoesNotPassOptions()
    {
        var generator = new FakeTextGenerator { Response = "{}" };
        var translator = new SceneDescriptionTranslator(generator);

        // La risposta vuota non è una traduzione valida: qui conta solo che la richiesta sia partita senza opzioni.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            translator.TranslateAsync(new[] { new SceneDescriptionInput(1, "Una scena di prova.") }));

        Assert.True(generator.Calls >= 1);
        Assert.Null(generator.LastOptions);
    }

    [Fact]
    public async Task OtherServices_NeverPassOptionsOnAnyRequest()
    {
        var generator = new FakeTextGenerator { Response = "{}" };

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new SceneDescriptionTranslator(generator)
                .TranslateAsync(new[] { new SceneDescriptionInput(1, "Una scena di prova.") }));

        Assert.NotEmpty(generator.OptionsList);
        Assert.All(generator.OptionsList, Assert.Null);
    }

    [Fact]
    public void OnlyScriptGeneration_DefinesGenerationOptions()
    {
        var holders = typeof(ScriptGenerationService).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(TextGenerationOptions)))
            .Select(f => $"{f.DeclaringType!.Name}.{f.Name}")
            .ToArray();

        Assert.Equal(new[] { "ScriptGenerationService.GenerationOptions" }, holders);
    }
}
