using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

public class ScriptGenerationServiceTests
{
    private const string ValidJson = """
        {
          "title": "  Titolo generato ",
          "hook": "Hook generato",
          "scenes": [
            { "narration": "Narrazione 1", "visualDescription": "Visuale 1", "estimatedDurationSeconds": 5 },
            { "narration": "Narrazione 2", "visualDescription": "Visuale 2", "estimatedDurationSeconds": 8 }
          ]
        }
        """;

    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeScriptStore _scripts = new();
    private readonly FakeTextGenerator _generator = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ScriptGenerationService _service;
    private readonly Channel _channel;

    public ScriptGenerationServiceTests()
    {
        _service = new ScriptGenerationService(
            _generator,
            new IdeaService(_ideas, _channels, _time),
            new ChannelService(_channels, _time),
            new ScriptService(_scripts, _ideas, _time));

        _channel = _channels.AddChannel("TechDaily");
    }

    [Fact]
    public async Task Generate_ValidJson_CreatesDraftScriptWithScenes()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson;

        var script = await _service.GenerateAsync(idea.Id);

        Assert.True(script.Id > 0);
        Assert.Equal(idea.Id, script.IdeaId);
        Assert.Equal("Titolo generato", script.Title);
        Assert.Equal("Hook generato", script.Hook);
        Assert.Equal(ScriptStatus.Draft, script.Status);
        Assert.Equal(new[] { 1, 2 }, script.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal("Narrazione 2", script.Scenes[1].Narration);
        Assert.Equal("Visuale 2", script.Scenes[1].VisualDescription);
        Assert.Equal(8, script.Scenes[1].EstimatedDurationSeconds);
        Assert.Equal(1, _scripts.Count);
    }

    [Fact]
    public async Task Generate_PromptContainsIdeaAndChannelData()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson;

        await _service.GenerateAsync(idea.Id);

        Assert.Contains("Idea di test", _generator.LastUserPrompt);
        Assert.Contains("Descrizione di test", _generator.LastUserPrompt);
        Assert.Contains("TechDaily", _generator.LastUserPrompt);
        Assert.Contains("Tech", _generator.LastUserPrompt);
        Assert.Contains("it", _generator.LastUserPrompt);
    }

    [Fact]
    public async Task Generate_MalformedJson_ThrowsTextGenerationExceptionAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = "questo non è json";

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_NoScenes_ThrowsValidationAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = """{ "title": "T", "hook": "H", "scenes": [] }""";

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes", ex.Field);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_SceneDurationOutOfRange_ThrowsValidationAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = """
            { "title": "T", "hook": "H",
              "scenes": [ { "narration": "N", "visualDescription": "V", "estimatedDurationSeconds": 0 } ] }
            """;

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[0].EstimatedDurationSeconds", ex.Field);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_GeneratorFails_PropagatesAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_IdeaNotApproved_ThrowsWithoutCallingGenerator()
    {
        var idea = await AddIdeaAsync(IdeaStatus.New);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(nameof(Script.IdeaId), ex.Field);
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Generate_UnknownIdea_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GenerateAsync(999));

        Assert.Equal(0, _generator.Calls);
    }

    private async Task<Idea> AddIdeaAsync(IdeaStatus status)
    {
        var idea = new Idea(_channel.Id, "Idea di test", "Descrizione di test", _time.Now);
        if (status != IdeaStatus.New)
        {
            idea.SetStatus(status, _time.Now);
        }

        await _ideas.AddAsync(idea);
        return idea;
    }
}