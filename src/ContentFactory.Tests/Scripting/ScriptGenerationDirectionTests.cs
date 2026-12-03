using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

/// <summary>Generazione dello script con lo schema semplificato: cast con tratti, quattro campi di regia per scena.</summary>
public class ScriptGenerationDirectionTests
{
    private const string LilliTraits = "piccolo piccione, piume grigio-perla, petto lilla";
    private const string PippoTraits = "coniglietto, pelo color crema, fiocco azzurro sulla testa";

    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _ideas = new();
    private readonly FakeScriptStore _scripts = new();
    private readonly FakeGenerationFormatStore _formats = new();
    private readonly FakeTextGenerator _generator = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ScriptGenerationService _service;
    private readonly Channel _channel;

    public ScriptGenerationDirectionTests()
    {
        _service = CreateService(_generator);
        _channel = _channels.AddChannel("Canale");
    }

    private ScriptGenerationService CreateService(ITextGenerator generator)
        => new(
            generator,
            new IdeaService(_ideas, _channels, _time),
            new ChannelService(_channels, _formats, _time),
            new ScriptService(_scripts, _ideas, _time),
            _formats);

    // ---- Schema ----

    [Fact]
    public void Schema_HasCastWithTraitsAndFourDirectionFieldsPerScene()
    {
        var schema = JsonNode.Parse(ScriptResponseSchema.Json)!;

        Assert.Equal(
            new[] { "title", "hook", "cast", "scenes" },
            schema["properties"]!.AsObject().Select(p => p.Key).ToArray()); // il cast viene prima delle scene

        var cast = schema["properties"]!["cast"]!["items"]!;
        Assert.Equal(new[] { "name", "identifyingTraits" }, cast["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(new[] { "name", "identifyingTraits" }, cast["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

        var scene = schema["properties"]!["scenes"]!["items"]!;
        var fields = new[] { "narration", "estimatedDurationSeconds", "event", "shot", "composition", "setting" };
        Assert.Equal(fields, scene["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(fields, scene["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void Schema_NoLongerAsksForIndependentFieldsOrAFreeAppearance()
    {
        foreach (var removed in new[] { "appearance", "staging", "placement", "pose", "action", "interactions", "details" })
        {
            Assert.DoesNotContain($"\"{removed}\"", ScriptResponseSchema.Json);
        }
    }

    [Fact]
    public async Task Generate_SendsTheSchemaAndTheScriptSpecificOptions()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(ScriptResponseSchema.Json, _generator.LastSchema);
        Assert.Same(ScriptGenerationService.GenerationOptions, _generator.LastOptions);
        Assert.Equal(8192, _generator.LastOptions!.NumCtx);
        Assert.Equal(0.4, _generator.LastOptions.Temperature);
        Assert.Null(_generator.LastOptions.Seed); // nessun seed fisso
    }

    [Fact]
    public async Task Generate_RetryRequestUsesTheSameOptions()
    {
        var idea = await AddApprovedIdeaAsync();
        var invalidFirst = Build(Array.Empty<object>(), new[] { SceneJson(1, 6, "", "", "", "") });
        _generator.Enqueue(invalidFirst).Enqueue(StructuredJson());

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(2, _generator.Calls);
        Assert.Same(ScriptGenerationService.GenerationOptions, _generator.LastOptions);
    }

    // ---- HTTP reale (con handler finto): le opzioni arrivano davvero a Ollama ----

    [Fact]
    public async Task Generate_ThroughOllamaGenerator_SendsNumCtxAndTemperatureOnlyInThatRequest()
    {
        var idea = await AddApprovedIdeaAsync();
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                message = new { role = "assistant", content = StructuredJson() },
                done = true,
                done_reason = "stop"
            }))
        });
        var ollama = new OllamaTextGenerator(
            new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434/") },
            new OllamaOptions { Model = "qwen3:8b", TimeoutSeconds = 5 });

        var script = await CreateService(ollama).GenerateAsync(idea.Id);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/chat", request.PathAndQuery);
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.Equal("qwen3:8b", body["model"]!.GetValue<string>());
        Assert.False(body["think"]!.GetValue<bool>());
        Assert.NotNull(body["format"]);
        Assert.Equal(8192, body["options"]!["num_ctx"]!.GetValue<int>());
        Assert.Equal(0.4, body["options"]!["temperature"]!.GetValue<double>());
        Assert.Null(body["options"]!["seed"]);
        Assert.Equal(2, body["options"]!.AsObject().Count);
        Assert.Equal(5, script.Scenes.Count);
    }

    // ---- Deserializzazione e composizione ----

    [Fact]
    public async Task Generate_StructuredJson_SavesTheComposedVisualDescriptionAsPlainString()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Titolo", script.Title);
        Assert.Equal("Hook", script.Hook);
        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal("Narrazione 1", script.Scenes[0].Narration);
        Assert.Equal(6, script.Scenes[0].EstimatedDurationSeconds);
        Assert.Equal(
            "Campo medio frontale. " +
            $"Lilli ({LilliTraits}) porge un fiore a Pippo ({PippoTraits}). " +
            "Lilli è al centro con un'ala protesa verso Pippo, che è a destra e guarda il fiore. " +
            "Giardino con un vialetto alle spalle.",
            script.Scenes[0].VisualDescription);
        Assert.Equal(1, _scripts.Count);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Generate_CastTraitsAreIdenticalInEverySceneWhereTheSubjectAppears()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        var scenes = (await _service.GenerateAsync(idea.Id)).Scenes;

        Assert.Contains($"Lilli ({LilliTraits})", scenes[0].VisualDescription);
        Assert.Contains($"Lilli ({LilliTraits})", scenes[1].VisualDescription);
        Assert.Contains($"Lilli ({LilliTraits})", scenes[2].VisualDescription);
        Assert.Contains($"Lilli ({LilliTraits})", scenes[4].VisualDescription);
        Assert.Contains($"Pippo ({PippoTraits})", scenes[0].VisualDescription);
        Assert.Contains($"Pippo ({PippoTraits})", scenes[2].VisualDescription);
    }

    [Fact]
    public async Task Generate_SubjectsAbsentFromAScene_AreNotAddedToIt()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        var scenes = (await _service.GenerateAsync(idea.Id)).Scenes;

        Assert.DoesNotContain("Pippo", scenes[1].VisualDescription); // scena 2: solo Lilli
        Assert.DoesNotContain("Lilli", scenes[3].VisualDescription); // scena 4: nessun soggetto del cast
        Assert.DoesNotContain("Pippo", scenes[3].VisualDescription);
        Assert.Equal(
            "Primo piano. Un fiore giallo spunta dal sentiero. Il fiore è al centro, con il gambo dritto. Sentiero di ghiaia.",
            scenes[3].VisualDescription);
    }

    [Fact]
    public async Task Generate_ObjectsAndSettings_ArePartOfTheDescriptionAsWritten()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        var scene = (await _service.GenerateAsync(idea.Id)).Scenes[2].VisualDescription;

        Assert.Contains("la panchina di legno scuro sullo sfondo", scene);
        Assert.EndsWith("Piazza con una fontana al centro.", scene);
    }

    [Fact]
    public async Task Generate_ContentWithoutCast_StillComposesTheDescription()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = Build(
            Array.Empty<object>(),
            Enumerable.Range(1, 5).Select(i => SceneJson(
                i, 6, $"Il rullo spinge il foglio {i}", "Campo stretto sul rullo", "Il foglio entra da sinistra", "Officina")));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(
            "Campo stretto sul rullo. Il rullo spinge il foglio 1. Il foglio entra da sinistra. Officina.",
            script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_MissingOptionalFieldsInTheJson_AreHandled()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = JsonSerializer.Serialize(new
        {
            title = "T",
            hook = "H",
            scenes = Enumerable.Range(1, 5).Select(i => new
            {
                narration = $"Narrazione {i}",
                estimatedDurationSeconds = 6,
                composition = "Lilli saluta" // niente cast, evento, inquadratura né ambiente
            })
        });

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Lilli saluta.", script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_CastMemberWithBlankNameOrNoTraits_IsIgnoredSafely()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = Build(
            new object[]
            {
                new { name = "", identifyingTraits = new[] { "x" } },
                new { name = "Vuoto", identifyingTraits = Array.Empty<string>() },
                Member("Lilli", "piccione")
            },
            Enumerable.Range(1, 5).Select(i => SceneJson(i, 6, "Vuoto e Lilli si incontrano", "Campo medio", "", "")));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Campo medio. Vuoto e Lilli (piccione) si incontrano.", script.Scenes[0].VisualDescription);
    }

    // ---- Compatibilità ----

    [Fact]
    public async Task Generate_ResponseInThePreviousFormat_KeepsTheVisualDescriptionAsIs()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = JsonSerializer.Serialize(new
        {
            title = "T",
            hook = "H",
            scenes = Enumerable.Range(1, 5).Select(i => new
            {
                narration = $"Narrazione {i}",
                visualDescription = $"Visuale {i}",
                estimatedDurationSeconds = 6
            })
        });

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Visuale 3", script.Scenes[2].VisualDescription);
    }

    [Fact]
    public async Task Generate_SceneWithoutAnyDirection_FailsFormatValidationAsBefore()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = Build(
            Array.Empty<object>(),
            Enumerable.Range(1, 5).Select(i => SceneJson(i, 6, "", "", "", "")));

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[0].VisualDescription", ex.Field);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_SavedScenesAreOrdinaryScenes_WithOrderAndLimit()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Response = StructuredJson();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, script.Scenes.Select(s => s.Order).ToArray());
        Assert.All(script.Scenes, s => Assert.InRange(s.VisualDescription.Length, 1, Scene.VisualDescriptionMaxLength));
        Assert.Equal(ScriptStatus.Draft, script.Status);
        Assert.Equal(script.Id, (await _scripts.GetByIdAsync(script.Id))!.Id);
    }

    // ---- Limite di 2000 caratteri ----

    [Fact]
    public async Task Generate_ComposedDescriptionOverTheLimit_ThrowsExplicitErrorWithoutSavingOrTruncating()
    {
        var idea = await AddApprovedIdeaAsync();
        var huge = string.Join(" ", Enumerable.Range(1, 400).Select(i => $"gesto{i}"));
        _generator.Response = Build(
            new[] { Member("Lilli", "piccione") },
            Enumerable.Range(1, 5).Select(i => SceneJson(
                i, 6, "Lilli saluta", "Campo medio", i == 3 ? huge : "Lilli è al centro", "Bosco")));

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[2].VisualDescription", ex.Field);
        Assert.Contains("Scena 3", ex.Message);
        Assert.Contains("2000", ex.Message);
        Assert.Contains("troncato", ex.Message);
        Assert.Equal(0, _scripts.Count);
        Assert.Equal(1, _generator.Calls); // nessun nuovo tentativo: il limite non è un problema di formato
    }

    [Fact]
    public async Task Generate_DescriptionExactlyAtTheLimit_IsSavedWholeWithoutTruncation()
    {
        var idea = await AddApprovedIdeaAsync();
        var composition = new string('x', Scene.VisualDescriptionMaxLength - 1); // più il punto finale: 2000
        _generator.Response = Build(
            Array.Empty<object>(),
            Enumerable.Range(1, 5).Select(i => SceneJson(i, 6, "", "", composition, "")));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(Scene.VisualDescriptionMaxLength, script.Scenes[0].VisualDescription.Length);
        Assert.EndsWith("x.", script.Scenes[0].VisualDescription);
    }

    // ---- Helper ----

    private static object Member(string name, params string[] traits) => new { name, identifyingTraits = traits };

    private static object SceneJson(int number, int seconds, string ev, string shot, string composition, string setting)
        => new
        {
            narration = $"Narrazione {number}",
            estimatedDurationSeconds = seconds,
            @event = ev,
            shot,
            composition,
            setting
        };

    private static string Build(object[] cast, IEnumerable<object> scenes)
        => JsonSerializer.Serialize(new { title = "  Titolo ", hook = "Hook", cast, scenes });

    /// <summary>5 scene (30 s in totale): cast di due soggetti, oggetti, interazioni e ambienti diversi.</summary>
    private static string StructuredJson()
    {
        var cast = new[]
        {
            Member("Lilli", "piccolo piccione", "piume grigio-perla", "petto lilla"),
            Member("Pippo", "coniglietto", "pelo color crema", "fiocco azzurro sulla testa")
        };

        var scenes = new[]
        {
            SceneJson(1, 6, "Lilli porge un fiore a Pippo", "Campo medio frontale",
                "Lilli è al centro con un'ala protesa verso Pippo, che è a destra e guarda il fiore",
                "Giardino con un vialetto alle spalle"),
            SceneJson(2, 6, "Lilli vola sopra i fiori", "Campo lungo dall'alto",
                "Lilli in alto a sinistra, i fiori sparsi sotto di lei", "Aiuole fiorite sotto un cielo aperto"),
            SceneJson(3, 6, "Pippo indica la fontana a Lilli", "Campo medio di lato",
                "Pippo a destra con una zampa tesa verso la fontana, Lilli a sinistra guarda la fontana, " +
                "la panchina di legno scuro sullo sfondo",
                "Piazza con una fontana al centro"),
            SceneJson(4, 6, "Un fiore giallo spunta dal sentiero", "Primo piano",
                "Il fiore è al centro, con il gambo dritto", "Sentiero di ghiaia"),
            SceneJson(5, 6, "Lilli saluta dal cancello", "Campo medio alle spalle di Lilli",
                "Lilli è a destra, rivolta verso il cancello aperto", "Cancello di ferro aperto su un prato")
        };

        return Build(cast, scenes);
    }

    private async Task<Idea> AddApprovedIdeaAsync()
    {
        var idea = new Idea(_channel.Id, "Idea", "Descrizione", _time.Now);
        idea.SetStatus(IdeaStatus.Approved, _time.Now);
        await _ideas.AddAsync(idea);
        return idea;
    }
}
