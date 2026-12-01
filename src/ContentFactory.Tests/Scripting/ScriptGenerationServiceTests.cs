using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

public class ScriptGenerationServiceTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeScriptStore _scripts = new();
    private readonly FakeGenerationFormatStore _formats = new();
    private readonly FakeTextGenerator _generator = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ScriptGenerationService _service;
    private readonly Channel _channel;

    public ScriptGenerationServiceTests()
    {
        _service = new ScriptGenerationService(
            _generator,
            new IdeaService(_ideas, _channels, _time),
            new ChannelService(_channels, _formats, _time),
            new ScriptService(_scripts, _ideas, _time),
            _formats);

        _channel = _channels.AddChannel("TechDaily");
    }

    // ---- Esito positivo e prompt ----

    [Fact]
    public async Task Generate_ValidJson_CreatesDraftScriptWithScenes()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.True(script.Id > 0);
        Assert.Equal(idea.Id, script.IdeaId);
        Assert.Equal("Titolo generato", script.Title);
        Assert.Equal("Hook generato", script.Hook);
        Assert.Equal(ScriptStatus.Draft, script.Status);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, script.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal("Narrazione 2", script.Scenes[1].Narration);
        Assert.Equal("Visuale 2", script.Scenes[1].VisualDescription);
        Assert.Equal(6, script.Scenes[1].EstimatedDurationSeconds);
        Assert.Equal(1, _scripts.Count);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Generate_PromptContainsIdeaAndChannelData()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson();

        await _service.GenerateAsync(idea.Id);

        Assert.Contains("Idea di test", _generator.LastUserPrompt);
        Assert.Contains("Descrizione di test", _generator.LastUserPrompt);
        Assert.Contains("TechDaily", _generator.LastUserPrompt);
        Assert.Contains("Tech", _generator.LastUserPrompt);
        Assert.Contains("it", _generator.LastUserPrompt);
    }

    [Fact]
    public async Task Generate_ChannelWithoutFormat_UsesDefaultFormat()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson();

        await _service.GenerateAsync(idea.Id);

        // Vincoli del formato di sistema (5-8 scene, 3-10 secondi, 60 secondi in totale).
        var prompt = _generator.LastUserPrompt!;
        Assert.Contains("da 5 a 8", prompt);
        Assert.Contains("da 3 a 10", prompt);
        Assert.Contains("non superiore a 60 secondi", prompt);
        Assert.Equal(0, _formats.Count);
    }

    [Fact]
    public async Task Generate_ChannelWithFormat_UsesThatFormatInPromptAndValidation()
    {
        var format = await AddFormatAsync(minScenes: 2, maxScenes: 3, maxTotalSeconds: 30, instructions: "Istruzioni del formato");
        SetChannelFormat(format.Id);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = Json(5, 8); // 2 scene: non valido per il formato predefinito, valido per questo.

        var script = await _service.GenerateAsync(idea.Id);

        var prompt = _generator.LastUserPrompt!;
        Assert.Contains("da 2 a 3", prompt);
        Assert.Contains("non superiore a 30 secondi", prompt);
        Assert.Contains("Istruzioni del formato", prompt);
        Assert.Equal(2, script.Scenes.Count);
        Assert.Equal(1, _generator.Calls);
    }

    // ---- Formato non utilizzabile ----

    [Fact]
    public async Task Generate_FormatNotFound_ThrowsExplicitErrorWithoutCallingGeneratorOrSaving()
    {
        SetChannelFormat(999);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Contains("999", ex.Message);
        Assert.Equal(0, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_FormatInactive_ThrowsExplicitErrorWithoutCallingGeneratorOrSaving()
    {
        var format = await AddFormatAsync(isActive: false);
        SetChannelFormat(format.Id);
        var idea = await AddIdeaAsync(IdeaStatus.Approved);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Contains(format.Name, ex.Message);
        Assert.Equal(0, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- Validazione di formato e nuovo tentativo ----

    [Fact]
    public async Task Generate_FirstAttemptInvalidSecondValid_RetriesOnceWithIssuesAndSavesOnce()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Enqueue(Json(5, 5, 5)); // 3 scene: sotto il minimo del formato predefinito
        _generator.Enqueue(ValidJson());

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(2, _generator.Calls);
        Assert.Equal(1, _scripts.Count);
        Assert.Equal(5, script.Scenes.Count);

        // Il primo prompt non contiene correzioni; il secondo sì, con il problema riscontrato.
        Assert.DoesNotContain("CORREZIONI RICHIESTE", _generator.UserPrompts[0]);
        Assert.Contains("CORREZIONI RICHIESTE", _generator.UserPrompts[1]);
        Assert.Contains("Il numero di scene è 3", _generator.UserPrompts[1]);
        Assert.StartsWith(_generator.UserPrompts[0], _generator.UserPrompts[1]);
        Assert.Equal(_generator.SystemPrompts[0], _generator.SystemPrompts[1]);
    }

    [Fact]
    public async Task Generate_BothAttemptsInvalid_ThrowsExplicitErrorAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Enqueue(Json(5, 5, 5));
        _generator.Enqueue(Json(5, 5));

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes", ex.Field);
        Assert.Contains("nuovo tentativo", ex.Message);
        Assert.Contains("Il numero di scene è 2", ex.Message); // problemi del secondo risultato
        Assert.Equal(2, _generator.Calls); // un solo tentativo aggiuntivo
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_SceneDurationOutOfFormat_ReportsSceneFieldAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = Json(5, 5, 0, 5, 5);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[2].EstimatedDurationSeconds", ex.Field);
        Assert.Equal(2, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_NoScenesOnBothAttempts_ThrowsValidationAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = """{ "title": "T", "hook": "H", "scenes": [] }""";

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes", ex.Field);
        Assert.Equal(2, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_ValidFormatButInvalidTitle_ThrowsFromScriptServiceWithoutRetry()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = JsonWithTitle(new string('x', Script.TitleMaxLength + 1), 5, 5, 5, 5, 5);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(nameof(Script.Title), ex.Field);
        Assert.Equal(1, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- JSON malformato ed errori del generatore ----

    [Fact]
    public async Task Generate_MalformedJson_ThrowsTextGenerationExceptionWithoutRetryAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = "questo non è json";

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(1, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_MalformedJsonOnRetry_ThrowsTextGenerationExceptionAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Enqueue(Json(5, 5, 5));
        _generator.Enqueue("non è json");

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(2, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_GeneratorFails_PropagatesWithoutRetryAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
        Assert.Equal(1, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_GeneratorFailsOnRetry_PropagatesAndDoesNotSave()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Enqueue(Json(5, 5, 5));
        _generator.EnqueueFailure(new TextGenerationException("Timeout"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Timeout", ex.Message);
        Assert.Equal(2, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- Idea ----

    [Fact]
    public async Task Generate_IdeaNotApproved_ThrowsWithoutCallingGenerator()
    {
        var idea = await AddIdeaAsync(IdeaStatus.New);

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(nameof(Script.IdeaId), ex.Field);
        Assert.Equal(0, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_UnknownIdea_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GenerateAsync(999));

        Assert.Equal(0, _generator.Calls);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- Collegamento al job ----

    [Fact]
    public async Task Generate_WithSourceJobId_RecordsItOnScript()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson();

        var script = await _service.GenerateAsync(idea.Id, CancellationToken.None, sourceJobId: 42);

        Assert.Equal(42, script.SourceJobId);
        Assert.Equal(1, _scripts.Count);
    }

    [Fact]
    public async Task Generate_WithoutSourceJobId_LeavesItNull()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Response = ValidJson();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Null(script.SourceJobId);
    }

    [Fact]
    public async Task Generate_RetrySucceedsWithSourceJobId_RecordsItOnTheSingleSavedScript()
    {
        var idea = await AddIdeaAsync(IdeaStatus.Approved);
        _generator.Enqueue(Json(5, 5, 5));
        _generator.Enqueue(ValidJson());

        var script = await _service.GenerateAsync(idea.Id, CancellationToken.None, sourceJobId: 7);

        Assert.Equal(7, script.SourceJobId);
        Assert.Equal(1, _scripts.Count);
    }

    // ---- Helper ----

    /// <summary>JSON con un titolo con spazi (verifica del trim), hook e una scena per ogni durata indicata.</summary>
    private static string Json(params int[] durations) => JsonWithTitle("  Titolo generato ", durations);

    private static string JsonWithTitle(string title, params int[] durations)
        => JsonSerializer.Serialize(new
        {
            title,
            hook = "Hook generato",
            scenes = durations.Select((seconds, i) => new
            {
                narration = $"Narrazione {i + 1}",
                visualDescription = $"Visuale {i + 1}",
                estimatedDurationSeconds = seconds
            })
        });

    /// <summary>5 scene, conformi al formato predefinito (5-8 scene da 3 a 10 secondi, al massimo 60 in totale).</summary>
    private static string ValidJson() => Json(5, 6, 7, 8, 9);

    private async Task<GenerationFormat> AddFormatAsync(
        int minScenes = 2, int maxScenes = 3, int maxTotalSeconds = 30, string instructions = "",
        bool isActive = true)
    {
        var format = new GenerationFormat(
            "Formato di test", minScenes, maxScenes, 3, 10, maxTotalSeconds, 0, instructions, _time.Now);
        if (!isActive)
        {
            format.SetActive(false, _time.Now);
        }

        await _formats.AddAsync(format);
        return format;
    }

    private void SetChannelFormat(int formatId)
        => _channel.SetEditorialContext(string.Empty, string.Empty, string.Empty, formatId, _time.Now);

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
