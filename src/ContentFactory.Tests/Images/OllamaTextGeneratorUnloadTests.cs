using System.Net;
using System.Text.Json.Nodes;
using ContentFactory.Core.Ai;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

public class OllamaTextGeneratorUnloadTests
{
    private static OllamaTextGenerator Create(FakeHttpMessageHandler handler)
        => new(
            new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434/") },
            new OllamaOptions { Model = "qwen3:8b", TimeoutSeconds = 5 });

    [Fact]
    public async Task Unload_SendsAGenerateRequestWithKeepAliveZeroForTheConfiguredModel()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await Create(handler).UnloadAsync();

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/generate", request.PathAndQuery);

        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.Equal("qwen3:8b", body["model"]!.GetValue<string>());
        Assert.Equal(0, body["keep_alive"]!.GetValue<int>());
        Assert.Null(body["prompt"]);
    }

    [Fact]
    public async Task Unload_ErrorResponse_ThrowsTextGenerationException()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("errore interno")
        });

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => Create(handler).UnloadAsync());

        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async Task Unload_Unreachable_ThrowsTextGenerationException()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new HttpRequestException("rifiutata"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => Create(handler).UnloadAsync());

        Assert.Contains("Ollama", ex.Message);
    }

    [Fact]
    public void Generator_IsBothATextGeneratorAndAModelUnloader()
    {
        var generator = Create(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        Assert.IsAssignableFrom<ITextGenerator>(generator);
        Assert.IsAssignableFrom<IModelUnloader>(generator);
    }
}
