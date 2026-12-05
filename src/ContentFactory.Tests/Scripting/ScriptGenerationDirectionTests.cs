using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

/// <summary>
/// Generazione dello script in due fasi: (1) storia, cast ed evento visivo di ogni scena; (2) regia di ogni scena
/// (inquadratura, composizione, ambiente) con la scena precedente come riferimento.
/// </summary>
public class ScriptGenerationDirectionTests
{
    private const string LilliTraits = "piccolo piccione, piume grigio-perla, petto lilla";
    private const string PippoTraits = "coniglietto, pelo color crema, fiocco azzurro sulla testa";
    private const string GardenTraits = "giardino recintato, aiuole fiorite, vialetto di ghiaia";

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

    // Risponde alla fase 1 con la storia e a ogni richiesta di scena (riconosciuta dal suo prompt) con la sua regia.
    private void UseTwoPhaseResponder(Func<int, string>? sceneResponse = null, string? story = null)
    {
        _generator.Responder = (_, user) => user.Contains("REGIA DELLA SCENA", StringComparison.Ordinal)
            ? (sceneResponse ?? SceneDesign)(int.Parse(Regex.Match(user, @"SCENA (\d+) DI").Groups[1].Value))
            : story ?? Story();
    }

    private static bool IsSceneRequest(string user) => user.Contains("REGIA DELLA SCENA", StringComparison.Ordinal);

    // ---- Schemi ----

    [Fact]
    public void Schema_Phase1_HasCastAndNarrationDurationEventPresentAndLocationPerScene()
    {
        var schema = JsonNode.Parse(ScriptResponseSchema.Json)!;

        Assert.Equal(
            new[] { "title", "hook", "cast", "scenes" },
            schema["properties"]!.AsObject().Select(p => p.Key).ToArray()); // il cast viene prima delle scene

        var cast = schema["properties"]!["cast"]!["items"]!;
        Assert.Equal(new[] { "name", "identifyingTraits" }, cast["properties"]!.AsObject().Select(p => p.Key).ToArray());

        var scene = schema["properties"]!["scenes"]!["items"]!;
        var fields = new[] { "narration", "estimatedDurationSeconds", "event", "present", "location" };
        Assert.Equal(fields, scene["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(fields, scene["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
        Assert.Equal("array", scene["properties"]!["present"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Schema_Phase2_HasShotWithThreeClosedChoices_ElementsAndSetting()
    {
        var schema = JsonNode.Parse(ScriptResponseSchema.SceneJson(new[] { "Lilli", "Pippo" }))!;

        var fields = new[] { "shot", "elements", "setting" };
        Assert.Equal(fields, schema["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(fields, schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

        var shot = schema["properties"]!["shot"]!;
        Assert.Equal(new[] { "distance", "angle", "orientation" }, shot["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(SceneDirectionVocabulary.Distances, Enum(shot["properties"]!["distance"]!));
        Assert.Equal(SceneDirectionVocabulary.Angles, Enum(shot["properties"]!["angle"]!));
        Assert.Equal(SceneDirectionVocabulary.Orientations, Enum(shot["properties"]!["orientation"]!));
        Assert.Equal(3, shot["required"]!.AsArray().Count);

        var element = schema["properties"]!["elements"]!["items"]!;
        Assert.Equal(new[] { "subject", "text" }, element["properties"]!.AsObject().Select(p => p.Key).ToArray());
        Assert.Equal(2, element["required"]!.AsArray().Count);
        Assert.Null(element["properties"]!["depth"]);
        Assert.Equal("string", element["properties"]!["text"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Schema_Phase2_SubjectIsRestrictedToThePresentNames()
    {
        var schema = JsonNode.Parse(ScriptResponseSchema.SceneJson(new[] { "Lilli", " Pippo ", "lilli", " " }))!;

        var elements = schema["properties"]!["elements"]!;
        Assert.Equal(new[] { "Lilli", "Pippo" }, Enum(elements["items"]!["properties"]!["subject"]!));
        Assert.Equal(2, elements["maxItems"]!.GetValue<int>());
    }

    [Fact]
    public void Schema_Phase2_NamesWithQuotesAreEscaped_AndNoPresentNamesAllowNoElements()
    {
        var quoted = JsonNode.Parse(ScriptResponseSchema.SceneJson(new[] { "Il \"Gran\" Prato" }))!;
        Assert.Equal(new[] { "Il \"Gran\" Prato" }, Enum(quoted["properties"]!["elements"]!["items"]!["properties"]!["subject"]!));

        var none = JsonNode.Parse(ScriptResponseSchema.SceneJson(Array.Empty<string>()))!;
        Assert.Equal(0, none["properties"]!["elements"]!["maxItems"]!.GetValue<int>());
    }

    [Fact]
    public void Schemas_NoLongerAskForIndependentFieldsOrAFreeAppearance()
    {
        var phase2 = ScriptResponseSchema.SceneJson(new[] { "Lilli" });
        foreach (var removed in new[] { "appearance", "staging", "placement", "pose", "action", "interactions", "details", "composition", "side" })
        {
            Assert.DoesNotContain($"\"{removed}\"", ScriptResponseSchema.Json);
            Assert.DoesNotContain($"\"{removed}\"", phase2);
        }

        // La regia di scena non fa parte della richiesta della storia.
        foreach (var field in new[] { "shot", "elements", "setting" })
        {
            Assert.DoesNotContain($"\"{field}\"", ScriptResponseSchema.Json);
        }
    }

    private static string[] Enum(JsonNode property)
        => property["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    // ---- Flusso a due fasi ----

    [Fact]
    public async Task Generate_RunsOneStoryRequestThenOneRequestPerScene_WithTheRightSchemas()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(6, _generator.Calls);
        Assert.Equal(ScriptResponseSchema.Json, _generator.Schemas[0]);
        Assert.False(IsSceneRequest(_generator.UserPrompts[0]));
        Assert.All(_generator.UserPrompts.Skip(1), p => Assert.True(IsSceneRequest(p)));

        // Lo schema di ogni scena ammette solo i soggetti presenti in quella scena.
        Assert.Equal(ScriptResponseSchema.SceneJson(new[] { "Lilli", "Pippo" }), _generator.Schemas[1]);
        Assert.Equal(ScriptResponseSchema.SceneJson(new[] { "Lilli" }), _generator.Schemas[2]);
        Assert.Equal(ScriptResponseSchema.SceneJson(Array.Empty<string>()), _generator.Schemas[4]);
    }

    [Fact]
    public async Task Generate_EveryRequestUsesTheSameScriptOptions_SoTheModelIsNotReloaded()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        await _service.GenerateAsync(idea.Id);

        Assert.All(_generator.OptionsList, o => Assert.Same(ScriptGenerationService.GenerationOptions, o));
        Assert.Equal(8192, ScriptGenerationService.GenerationOptions.NumCtx);
        Assert.Equal(0.4, ScriptGenerationService.GenerationOptions.Temperature);
        Assert.Null(ScriptGenerationService.GenerationOptions.Seed);
    }

    [Fact]
    public async Task Generate_ScenePrompts_CarryPresentNamesLocationAndNeighbours_ButNoTraitsNorPreviousText()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        await _service.GenerateAsync(idea.Id);

        var first = _generator.UserPrompts[1];
        var second = _generator.UserPrompts[2];
        var last = _generator.UserPrompts[5];

        Assert.Contains("SCENA 1 DI 5", first);
        Assert.Contains("Narrazione: Narrazione 1", first);
        Assert.Contains("Evento da mostrare: Lilli porge un fiore a Pippo", first);
        Assert.Contains("Luogo: Cortile", first);
        Assert.Contains("- Lilli", first);
        Assert.Contains("- Pippo", first);
        Assert.DoesNotContain("Non visibili", first);
        Assert.Contains("Evento della scena successiva: Lilli vola sopra le aiuole", first);
        Assert.DoesNotContain("Scena precedente", first);

        // Nessun prompt di scena contiene i tratti del cast.
        foreach (var prompt in _generator.UserPrompts.Skip(1))
        {
            Assert.DoesNotContain("piccolo piccione", prompt);
            Assert.DoesNotContain("coniglietto", prompt);
            Assert.DoesNotContain("aiuole fiorite", prompt);
        }

        // La scena 2 conosce solo la combinazione e il luogo della 1, mai il testo composto.
        Assert.Contains("Scena precedente: inquadratura \"piano medio, livello degli occhi, frontale\"; luogo \"Cortile\".", second);
        Assert.DoesNotContain("vialetto", second);
        Assert.DoesNotContain("ala protesa", second);

        Assert.Contains("SCENA 5 DI 5", last);
        Assert.DoesNotContain("Evento della scena successiva", last);
    }

    [Fact]
    public async Task Generate_StoryPrompt_DoesNotContainTheSceneDirectionFields()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        await _service.GenerateAsync(idea.Id);

        Assert.Contains("\"event\"", _generator.UserPrompts[0]);
        Assert.Contains("\"present\"", _generator.UserPrompts[0]);
        Assert.DoesNotContain("\"elements\"", _generator.UserPrompts[0]);
        Assert.DoesNotContain("\"setting\"", _generator.UserPrompts[0]);
    }

    // ---- Composizione ----

    [Fact]
    public async Task Generate_ComposesShotSubjectsAndSetting_WithTraitsReusedByTheCode_AndNoEvent()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Titolo", script.Title);
        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal("Narrazione 1", script.Scenes[0].Narration);
        Assert.Equal(6, script.Scenes[0].EstimatedDurationSeconds);
        Assert.Equal(
            "Piano medio, livello degli occhi, frontale. " +
            $"Lilli ({LilliTraits}) in primo piano, ala protesa verso Pippo. " +
            $"Pippo ({PippoTraits}): guarda il fiore. " +
            "Il vialetto alle spalle.",
            script.Scenes[0].VisualDescription);
        Assert.DoesNotContain("porge un fiore", script.Scenes[0].VisualDescription); // l'evento non viene scritto
        Assert.Equal(1, _scripts.Count);
    }

    [Fact]
    public async Task Generate_SubjectsAbsentFromAScene_AreNotAddedToIt()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        var scenes = (await _service.GenerateAsync(idea.Id)).Scenes;

        Assert.Contains($"Lilli ({LilliTraits})", scenes[1].VisualDescription);
        Assert.DoesNotContain("Pippo", scenes[1].VisualDescription);
        Assert.DoesNotContain("coniglietto", scenes[1].VisualDescription);
        Assert.DoesNotContain("aiuole fiorite", scenes[1].VisualDescription); // il luogo del cast non è tra i presenti
    }

    [Fact]
    public async Task Generate_SceneWithNoPresentSubjects_FallsBackToTheEvent()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        var scenes = (await _service.GenerateAsync(idea.Id)).Scenes;

        Assert.Equal(
            "Dettaglio, dall'alto, frontale. Un fiore giallo spunta dal sentiero. Il sentiero di ghiaia è asciutto.",
            scenes[3].VisualDescription);
    }

    [Fact]
    public async Task Generate_UnknownPresentNames_AreDiscardedAndNeverReachThePromptOrTheSchema()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(
            story: Story(DefaultCast(), DefaultEvent, n => n == 1 ? new[] { "lilli", "Fantasma", "Lilli" } : new[] { "Lilli" }));

        await _service.GenerateAsync(idea.Id);

        Assert.DoesNotContain("Fantasma", _generator.UserPrompts[1]);
        Assert.DoesNotContain("Fantasma", _generator.Schemas[1]);
        Assert.Equal(ScriptResponseSchema.SceneJson(new[] { "Lilli" }), _generator.Schemas[1]);
    }

    [Fact]
    public async Task Generate_ContentWithoutCast_StillComposesTheDescriptionFromEventAndSetting()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(
            _ => SceneJson("campo lungo", "dall'alto", "laterale", Array.Empty<object>(), "Officina"),
            Story(Array.Empty<object>(), i => $"Il rullo spinge il foglio {i}", _ => Array.Empty<string>()));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(
            "Campo lungo, dall'alto, laterale. Il rullo spinge il foglio 1. Officina.",
            script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_MissingFieldsInASceneResponse_ComposeWhatIsThere()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(_ => "{}");

        var script = await _service.GenerateAsync(idea.Id);

        // Nessun elemento: i soggetti presenti restano con nome e tratti, senza inventare altro.
        Assert.Equal($"Lilli ({LilliTraits}) in primo piano. Pippo ({PippoTraits}).", script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_InvalidShotValuesAndElementFields_AreSilentlyDroppedByTheComposer()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(_ => JsonSerializer.Serialize(new
        {
            shot = new { distance = "zoom", angle = "dal basso", orientation = "inventato" },
            elements = new object[]
            {
                new { subject = "Lilli", text = "vola" },
                new { subject = "Estraneo", text = "SCARTATO" }
            },
            setting = "Prato"
        }));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(
            $"Dal basso. Lilli ({LilliTraits}) in primo piano, vola. Pippo ({PippoTraits}). Prato.",
            script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_CastMemberWithBlankNameOrNoTraits_IsIgnoredSafely()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(
            _ => SceneJson("piano medio", "livello degli occhi", "frontale", Array.Empty<object>(), ""),
            Story(
                new object[]
                {
                    new { name = "", identifyingTraits = new[] { "x" } },
                    new { name = "Vuoto", identifyingTraits = Array.Empty<string>() },
                    Member("Lilli", "piccione")
                },
                _ => "Vuoto e Lilli si incontrano",
                _ => new[] { "Vuoto", "Lilli" }));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal("Piano medio, livello degli occhi, frontale. Vuoto in primo piano. Lilli (piccione).", script.Scenes[0].VisualDescription);
        Assert.Contains("- Vuoto", _generator.UserPrompts[1]);
    }

    // ---- Correzioni: tetto e casi ammessi ----

    [Fact]
    public async Task Generate_CleanResponses_NeedNoCorrection()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(6, _generator.Calls); // 1 storia + 5 scene
        Assert.DoesNotContain(_generator.UserPrompts, p => p.Contains("CORREZIONE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Generate_NonPresentCastNameInElementText_TriggersOneCorrection_WhoseResultIsAccepted()
    {
        var idea = await AddApprovedIdeaAsync();
        // Scena 1: la prima risposta cita il Giardino (non presente); la correzione è pulita. Le altre usano il responder.
        _generator.Enqueue(Story())
            .Enqueue(SceneWithText(1, "ala protesa verso il Giardino"))
            .Enqueue(SceneWithText(1, "ala protesa verso Pippo"));
        _generator.Responder = (_, user) => SceneDesign(SceneNumber(user));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(7, _generator.Calls);
        Assert.Contains("CORREZIONE", _generator.UserPrompts[2]);
        Assert.Contains("cita Giardino, che non è visibile in questa scena", _generator.UserPrompts[2]);
        Assert.DoesNotContain("CORREZIONE", _generator.UserPrompts[1]);
        Assert.Contains("ala protesa verso Pippo", script.Scenes[0].VisualDescription);
        Assert.DoesNotContain("verso il Giardino", script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_CastNameAlreadyInTheSceneEvent_IsPlainTextAndDoesNotTriggerACorrection()
    {
        var idea = await AddApprovedIdeaAsync();
        // "Giardino" è un membro del cast non presente, ma la scena 1 lo cita già nell'evento: è un luogo, non un personaggio.
        _generator.Enqueue(Story(DefaultCast(), n => n == 1 ? "Lilli guarda il Giardino" : DefaultEvent(n)))
            .Enqueue(SceneWithText(1, "guarda il Giardino"));
        _generator.Responder = (_, user) => SceneDesign(SceneNumber(user));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(6, _generator.Calls); // storia + 5 scene, nessuna correzione
        Assert.DoesNotContain(_generator.UserPrompts, p => p.Contains("CORREZIONE", StringComparison.Ordinal));
        Assert.Contains("guarda il Giardino", script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_ACorrectionIsNeverRetried_EvenIfItStillContainsTheAnomaly()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Enqueue(Story())
            .Enqueue(SceneWithText(1, "guarda il Giardino"))
            .Enqueue(SceneWithText(1, "guarda ancora il Giardino"));
        _generator.Responder = (_, user) => SceneDesign(SceneNumber(user));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(7, _generator.Calls); // una sola correzione, nessun terzo tentativo per la scena 1
        Assert.Contains("guarda ancora il Giardino", script.Scenes[0].VisualDescription);
    }

    [Fact]
    public async Task Generate_CorrectionsAreCappedAtTwoPerScript_AndAtMostOnePerScene()
    {
        var idea = await AddApprovedIdeaAsync();
        // Ogni scena cita un soggetto non presente: solo le prime due scene ottengono una correzione.
        _generator.Responder = (_, user) => IsSceneRequest(user)
            ? SceneWithText(SceneNumber(user), "guarda il Giardino")
            : Story();

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(1 + 5 + SceneDirectionChecks.MaxCorrectionsPerScript, _generator.Calls);
        var corrected = _generator.UserPrompts
            .Where(p => p.Contains("CORREZIONE", StringComparison.Ordinal))
            .Select(SceneNumber)
            .ToArray();
        Assert.Equal(new[] { 1, 2 }, corrected);
        Assert.Equal(5, script.Scenes.Count); // lo script viene comunque salvato
    }

    [Fact]
    public async Task Generate_BothAnomaliesInTheSameScene_UseASingleCorrection()
    {
        var idea = await AddApprovedIdeaAsync();
        // Scene 1-2 con la stessa inquadratura; la 3 la ripete e cita un soggetto non presente.
        _generator.Responder = (_, user) => IsSceneRequest(user)
            ? SceneJson("piano medio", "livello degli occhi", "frontale",
                new object[] { El("Lilli", SceneNumber(user) == 3 ? "guarda il Giardino" : "vola") }, "Prato")
            : Story(DefaultCast(), DefaultEvent, _ => new[] { "Lilli" });

        await _service.GenerateAsync(idea.Id);

        var scene3Requests = _generator.UserPrompts.Where(p => p.Contains("SCENA 3 DI", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, scene3Requests.Length); // originale + una correzione
        Assert.Contains("cita Giardino", scene3Requests[1]);
        Assert.Contains("già stata usata dalle due scene precedenti", scene3Requests[1]);
    }

    [Fact]
    public async Task Generate_SameShotInThreeConsecutiveScenes_TriggersACorrectionOnTheThird()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Responder = (_, user) => IsSceneRequest(user)
            ? SceneJson("piano medio", "livello degli occhi", "frontale", new object[] { El("Lilli", "vola") }, "Prato")
            : Story(DefaultCast(), DefaultEvent, _ => new[] { "Lilli" });

        await _service.GenerateAsync(idea.Id);

        // Scene 1 e 2 uguali: nessun problema. La 3 ripete la stessa combinazione: una correzione. Le scene 4 e 5
        // restano uguali ma la correzione per ripetizione è una sola per script.
        var corrected = _generator.UserPrompts.Where(p => p.Contains("CORREZIONE", StringComparison.Ordinal)).ToArray();
        Assert.Single(corrected); // = SceneDirectionChecks.MaxRepeatedShotCorrectionsPerScript (1)
        Assert.Equal(1 + 5 + 1, _generator.Calls);
        Assert.Contains("SCENA 3 DI", corrected[0]);
        Assert.Contains("l'inquadratura \"piano medio, livello degli occhi, frontale\" è già stata usata dalle due scene precedenti", corrected[0]);
        Assert.DoesNotContain(
            _generator.UserPrompts, p => p.Contains("SCENA 2 DI", StringComparison.Ordinal) && p.Contains("CORREZIONE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Generate_TwoEqualShotsInARow_AreNeverCorrected()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Responder = (_, user) => IsSceneRequest(user)
            ? SceneJson(SceneNumber(user) is 3 or 4 ? "campo lungo" : "piano medio", "livello degli occhi", "frontale",
                new object[] { El("Lilli", "vola") }, "Prato")
            : Story(DefaultCast(), DefaultEvent, _ => new[] { "Lilli" });

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(6, _generator.Calls);
    }

    [Fact]
    public async Task Generate_IgnorableAnomalies_NeverCostACall()
    {
        var idea = await AddApprovedIdeaAsync();
        // Frasi simili, eco dei tratti, azioni poco credibili, nomi non menzionati, due elementi nella stessa cella.
        UseTwoPhaseResponder(n => SceneJson("piano medio", n % 2 == 0 ? "dall'alto" : "livello degli occhi", "frontale",
            new object[]
            {
                El("Lilli", "piccolo piccione che abbraccia il fiume con le zampe"),
                El("Pippo", "piccolo piccione che abbraccia il fiume con le zampe")
            },
            "Il prato"));

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(6, _generator.Calls);
    }

    // ---- Correzione per ripetizione: solo l'inquadratura, una sola volta, budget indipendente ----

    // Risponde con scene(numero, tentativo): il tentativo conta le richieste per la stessa scena (2 = correzione).
    private void UsePerCallResponder(Func<int, int, string> scene)
    {
        var attempts = new Dictionary<int, int>();
        _generator.Responder = (_, user) =>
        {
            if (!IsSceneRequest(user))
            {
                return Story(DefaultCast(), DefaultEvent, _ => new[] { "Lilli" });
            }

            var n = SceneNumber(user);
            attempts[n] = attempts.GetValueOrDefault(n) + 1;
            return scene(n, attempts[n]);
        };
    }

    private static string Shot(string distance, string text, string setting = "Prato", string angle = "livello degli occhi",
        string orientation = "frontale")
        => SceneJson(distance, angle, orientation, new object[] { El("Lilli", text) }, setting);

    [Fact]
    public async Task Generate_RepetitionCorrection_ChangesOnlyTheShot_KeepingElementsAndSetting()
    {
        var idea = await AddApprovedIdeaAsync();
        UsePerCallResponder((n, attempt) =>
            n == 3 && attempt == 2
                ? SceneJson("campo lungo", "dall'alto", "laterale", new object[] { El("Lilli", "TESTO-NUOVO") }, "AMBIENTE-NUOVO")
                : n == 3
                    ? Shot("piano medio", "testo originale", "ambiente originale")
                    : Shot("piano medio", $"vola {n}"));

        var script = await _service.GenerateAsync(idea.Id);

        var scene3 = script.Scenes[2].VisualDescription;
        Assert.StartsWith("Campo lungo, dall'alto, laterale.", scene3); // la nuova inquadratura
        Assert.Contains("testo originale", scene3); // elementi della prima risposta
        Assert.Contains("Ambiente originale.", scene3); // ambiente della prima risposta
        Assert.DoesNotContain("TESTO-NUOVO", scene3);
        Assert.DoesNotContain("AMBIENTE-NUOVO", scene3);
    }

    [Fact]
    public async Task Generate_RepetitionCorrection_WithoutAValidNewShot_KeepsTheOriginalShot()
    {
        var idea = await AddApprovedIdeaAsync();
        UsePerCallResponder((n, attempt) =>
            n == 3 && attempt == 2
                ? JsonSerializer.Serialize(new { elements = Array.Empty<object>(), setting = "x" })
                : Shot("piano medio", $"vola {n}"));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.StartsWith("Piano medio, livello degli occhi, frontale.", script.Scenes[2].VisualDescription);
        Assert.Contains("vola 3", script.Scenes[2].VisualDescription);
    }

    [Fact]
    public async Task Generate_AtMostOneRepetitionCorrection_PerScript()
    {
        var idea = await AddApprovedIdeaAsync();
        UsePerCallResponder((n, _) => Shot("piano medio", $"vola {n}")); // la correzione non cambia nulla

        await _service.GenerateAsync(idea.Id);

        var corrections = _generator.UserPrompts
            .Where(p => p.Contains("CORREZIONE", StringComparison.Ordinal))
            .ToArray();
        Assert.Single(corrections);
        Assert.Contains("SCENA 3 DI", corrections[0]);
        Assert.Equal(1 + 5 + 1, _generator.Calls);
    }

    [Fact]
    public async Task Generate_ARepetitionCorrection_DoesNotConsumeTheNamesBudget()
    {
        var idea = await AddApprovedIdeaAsync();
        // Scene 1-3 con la stessa inquadratura (correzione per ripetizione alla 3); le scene 4 e 5 citano un soggetto
        // non presente: la scena 4 ha ancora una correzione per nomi a disposizione, la 5 no (tetto di 2 in tutto).
        UsePerCallResponder((n, attempt) => n switch
        {
            3 when attempt == 2 => Shot("campo lungo", "vola 3"),
            4 when attempt == 1 => Shot("dettaglio", "guarda il Giardino", angle: "dall'alto"),
            4 => Shot("dettaglio", "guarda il prato", angle: "dall'alto"),
            5 => Shot("veduta d'insieme", "guarda il Giardino", orientation: "laterale"),
            _ => Shot("piano medio", $"vola {n}")
        });

        var script = await _service.GenerateAsync(idea.Id);

        var corrected = _generator.UserPrompts
            .Where(p => p.Contains("CORREZIONE", StringComparison.Ordinal))
            .Select(SceneNumber)
            .ToArray();
        Assert.Equal(new[] { 3, 4 }, corrected);
        Assert.Equal(1 + 5 + SceneDirectionChecks.MaxCorrectionsPerScript, _generator.Calls);

        // La correzione per nomi della scena 4 adotta l'intera nuova risposta.
        Assert.Contains("guarda il prato", script.Scenes[3].VisualDescription);
        Assert.DoesNotContain("Giardino", script.Scenes[3].VisualDescription);
    }

    [Fact]
    public async Task Generate_ANamesCorrection_DoesNotPreventTheRepetitionCorrection()
    {
        var idea = await AddApprovedIdeaAsync();
        // Scena 1: nome non presente (correzione per nomi); poi scene 1-3 con la stessa inquadratura: la ripetizione
        // della 3 viene corretta comunque.
        UsePerCallResponder((n, attempt) =>
            n == 1 && attempt == 1
                ? Shot("piano medio", "guarda il Giardino")
                : n == 3 && attempt == 2
                    ? Shot("campo lungo", "vola 3")
                    : Shot("piano medio", $"vola {n}"));

        await _service.GenerateAsync(idea.Id);

        var corrected = _generator.UserPrompts
            .Where(p => p.Contains("CORREZIONE", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(new[] { 1, 3 }, corrected.Select(SceneNumber).ToArray());
        Assert.Contains("cita Giardino", corrected[0]);
        Assert.Contains("già stata usata dalle due scene precedenti", corrected[1]);
        Assert.Equal(1 + 5 + SceneDirectionChecks.MaxCorrectionsPerScript, _generator.Calls);
    }

    [Fact]
    public async Task Generate_MaximumNumberOfCalls_IsUnchanged()
    {
        var idea = await AddApprovedIdeaAsync();
        // Ogni scena ha entrambe le anomalie possibili: il totale non supera storia + scene + 2 correzioni.
        UsePerCallResponder((n, _) => Shot("piano medio", "guarda il Giardino"));

        await _service.GenerateAsync(idea.Id);

        Assert.Equal(1 + 5 + SceneDirectionChecks.MaxCorrectionsPerScript, _generator.Calls);
    }
    [Fact]
    public async Task Generate_FailingCorrection_KeepsTheFirstResponseAndDoesNotAbort()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Enqueue(Story())
            .Enqueue(SceneWithText(1, "guarda il Giardino"))
            .EnqueueFailure(new TextGenerationException("errore sulla correzione"));
        _generator.Responder = (_, user) => SceneDesign(SceneNumber(user));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(5, script.Scenes.Count);
        Assert.Contains("guarda il Giardino", script.Scenes[0].VisualDescription);
    }

    // ---- Errori della fase 2: nessun salvataggio ----

    [Fact]
    public async Task Generate_InvalidJsonInASceneRequest_ThrowsTextGenerationExceptionAndSavesNothing()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Enqueue(Story()).Enqueue(SceneDesign(1)).Enqueue("non è json");

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal(0, _scripts.Count);
        Assert.Equal(3, _generator.Calls); // nessun nuovo tentativo
    }

    [Fact]
    public async Task Generate_ProviderFailureInASceneRequest_StopsWithoutSaving()
    {
        var idea = await AddApprovedIdeaAsync();
        _generator.Enqueue(Story()).EnqueueFailure(new TextGenerationException("Ollama non raggiungibile"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Contains("Ollama", ex.Message);
        Assert.Equal(0, _scripts.Count);
    }

    // ---- Fase 1: validazione e formato precedente ----

    [Fact]
    public async Task Generate_StoryWithoutAnyEvent_FailsFormatValidationAndRetriesOnlyTheStory()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder(story: Story(Member("Lilli", "piccione").AsArray(), _ => ""));

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[0].VisualDescription", ex.Field);
        Assert.Equal(0, _scripts.Count);
        Assert.Equal(2, _generator.Calls); // storia + un nuovo tentativo, nessuna richiesta di scena
        Assert.All(_generator.UserPrompts, p => Assert.False(IsSceneRequest(p)));
    }

    [Fact]
    public async Task Generate_ResponseInThePreviousFormat_KeepsTheVisualDescriptionWithoutSceneRequests()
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
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Generate_SavedScenesAreOrdinaryScenes_WithOrderAndLimit()
    {
        var idea = await AddApprovedIdeaAsync();
        UseTwoPhaseResponder();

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
        UseTwoPhaseResponder(n => n == 3
            ? SceneJson("piano medio", "livello degli occhi", "frontale", new object[] { El("Pippo", huge) }, "Bosco")
            : SceneDesign(n));

        var ex = await Assert.ThrowsAsync<ScriptValidationException>(() => _service.GenerateAsync(idea.Id));

        Assert.Equal("Scenes[2].VisualDescription", ex.Field);
        Assert.Contains("Scena 3", ex.Message);
        Assert.Contains("2000", ex.Message);
        Assert.Contains("troncato", ex.Message);
        Assert.Equal(0, _scripts.Count);
    }

    [Fact]
    public async Task Generate_DescriptionExactlyAtTheLimit_IsSavedWholeWithoutTruncation()
    {
        var idea = await AddApprovedIdeaAsync();
        // "E." + " " + ambiente + "." = 2000 caratteri (nessun soggetto: l'evento è il ripiego).
        var setting = new string('x', Scene.VisualDescriptionMaxLength - 4);
        UseTwoPhaseResponder(
            _ => JsonSerializer.Serialize(new { setting }),
            Story(Array.Empty<object>(), _ => "e", _ => Array.Empty<string>()));

        var script = await _service.GenerateAsync(idea.Id);

        Assert.Equal(Scene.VisualDescriptionMaxLength, script.Scenes[0].VisualDescription.Length);
        Assert.EndsWith("x.", script.Scenes[0].VisualDescription);
    }

    // ---- HTTP reale (con handler finto): le opzioni arrivano a Ollama in tutte le richieste dello script ----

    [Fact]
    public async Task Generate_ThroughOllamaGenerator_EveryRequestCarriesNumCtxAndTemperature()
    {
        var idea = await AddApprovedIdeaAsync();
        var call = 0;
        var handler = new FakeHttpMessageHandler(_ =>
        {
            var content = call++ == 0 ? Story() : SceneDesign(call - 1);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    message = new { role = "assistant", content },
                    done = true,
                    done_reason = "stop"
                }))
            };
        });
        var ollama = new OllamaTextGenerator(
            new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434/") },
            new OllamaOptions { Model = "qwen3:8b", TimeoutSeconds = 5 });

        var script = await CreateService(ollama).GenerateAsync(idea.Id);

        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal(6, handler.Requests.Count);
        foreach (var request in handler.Requests)
        {
            Assert.Equal("/api/chat", request.PathAndQuery);
            var body = JsonNode.Parse(request.Body!)!.AsObject();
            Assert.Equal("qwen3:8b", body["model"]!.GetValue<string>());
            Assert.False(body["think"]!.GetValue<bool>());
            Assert.Equal(8192, body["options"]!["num_ctx"]!.GetValue<int>());
            Assert.Equal(0.4, body["options"]!["temperature"]!.GetValue<double>());
            Assert.Equal(2, body["options"]!.AsObject().Count);
        }

        // La prima richiesta usa lo schema della storia, le altre quello della scena (con i soggetti presenti).
        Assert.NotNull(JsonNode.Parse(handler.Requests[0].Body!)!["format"]!["properties"]!["cast"]);
        var sceneFormat = JsonNode.Parse(handler.Requests[1].Body!)!["format"]!;
        Assert.NotNull(sceneFormat["properties"]!["shot"]);
        Assert.Equal(
            new[] { "Lilli", "Pippo" },
            Enum(sceneFormat["properties"]!["elements"]!["items"]!["properties"]!["subject"]!));
    }

    // ---- Helper ----

    private static object Member(string name, params string[] traits) => new { name, identifyingTraits = traits };

    private static object El(string subject, string text)
        => new { subject, text };

    private static int SceneNumber(string user) => int.Parse(Regex.Match(user, @"SCENA (\d+) DI").Groups[1].Value);

    private static string SceneJson(string distance, string angle, string orientation, object[] elements, string setting)
        => JsonSerializer.Serialize(new { shot = new { distance, angle, orientation }, elements, setting });

    // Scena n con il testo di Lilli sostituito (per provocare o evitare le anomalie).
    private static string SceneWithText(int n, string lilliText)
        => SceneJson("piano medio", "livello degli occhi", "frontale",
            new object[] { El("Lilli", lilliText), El("Pippo", "guarda il fiore") }, "Il vialetto alle spalle");

    private static string Story() => Story(DefaultCast(), DefaultEvent);

    private static object[] DefaultCast() => new[]
    {
        Member("Lilli", "piccolo piccione", "piume grigio-perla", "petto lilla"),
        Member("Pippo", "coniglietto", "pelo color crema", "fiocco azzurro sulla testa"),
        Member("Giardino", "giardino recintato", "aiuole fiorite", "vialetto di ghiaia")
    };

    private static string DefaultEvent(int n) => n switch
    {
        1 => "Lilli porge un fiore a Pippo",
        2 => "Lilli vola sopra le aiuole",
        3 => "Pippo indica la fontana a Lilli",
        4 => "Un fiore giallo spunta dal sentiero",
        _ => "Lilli saluta dal cancello"
    };

    private static string[] DefaultPresent(int n) => n switch
    {
        1 => new[] { "Lilli", "Pippo" },
        2 => new[] { "Lilli" },
        3 => new[] { "Pippo", "Lilli" },
        4 => Array.Empty<string>(),
        _ => new[] { "Lilli" }
    };

    private static string DefaultLocation(int n) => n switch
    {
        1 or 2 => "Cortile",
        3 => "Piazza",
        4 => "Sentiero",
        _ => "Cancello"
    };

    private static string Story(object[] cast, Func<int, string> eventOf, Func<int, string[]>? presentOf = null)
        => JsonSerializer.Serialize(new
        {
            title = "  Titolo ",
            hook = "Hook",
            cast,
            scenes = Enumerable.Range(1, 5).Select(i => new
            {
                narration = $"Narrazione {i}",
                estimatedDurationSeconds = 6,
                @event = eventOf(i),
                present = (presentOf ?? DefaultPresent)(i),
                location = DefaultLocation(i)
            })
        });

    private static string SceneDesign(int n) => n switch
    {
        1 => SceneJson("piano medio", "livello degli occhi", "frontale",
            new[]
            {
                El("Lilli", "ala protesa verso Pippo"),
                El("Pippo", "guarda il fiore")
            },
            "Il vialetto alle spalle"),
        2 => SceneJson("campo lungo", "dall'alto", "laterale",
            new[] { El("Lilli", "vola sopra le aiuole") },
            "Aiuole sotto un cielo aperto"),
        3 => SceneJson("piano medio", "livello degli occhi", "laterale",
            new[]
            {
                El("Pippo", "zampa tesa verso la fontana"),
                El("Lilli", "guarda la fontana")
            },
            "Una fontana al centro della piazza"),
        4 => SceneJson("dettaglio", "dall'alto", "frontale", Array.Empty<object>(), "Il sentiero di ghiaia è asciutto"),
        _ => SceneJson("piano medio", "livello degli occhi", "alle spalle",
            new[] { El("Lilli", "rivolta verso il cancello aperto") },
            "Cancello di ferro aperto su un prato")
    };

    private async Task<Idea> AddApprovedIdeaAsync()
    {
        var idea = new Idea(_channel.Id, "Idea", "Descrizione", _time.Now);
        idea.SetStatus(IdeaStatus.Approved, _time.Now);
        await _ideas.AddAsync(idea);
        return idea;
    }
}

internal static class ObjectArrayExtensions
{
    public static object[] AsArray(this object item) => new[] { item };
}
