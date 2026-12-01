using System.Text.Json.Nodes;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Images;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Images;

public sealed class SceneTranslationStoreAndServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cf-translation-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ComfyUiOptions _options;
    private readonly SceneTranslationStore _store;
    private readonly FakeTextGenerator _text = new();
    private readonly FakeModelUnloader _unloader = new();
    private readonly OllamaOptions _ollama = new();
    private readonly TestTimeProvider _time = new(Now);

    public SceneTranslationStoreAndServiceTests()
    {
        _options = new ComfyUiOptions { ImagesDirectory = _dir };
        _store = new SceneTranslationStore(_options);
        _text.Responder = (_, user) => TranslationResponses.ForPrompt(user);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private SceneTranslationService Service(bool withUnloader = true)
        => new(
            new SceneDescriptionTranslator(_text), _store, _time,
            NullLogger<SceneTranslationService>.Instance,
            withUnloader ? _unloader : null, _ollama);

    private static Script NewScript(int id = 1, params string[] descriptions)
    {
        var script = new Script(1, "Titolo", "Hook", Now);
        script.ReplaceScenes(
            descriptions.Select((d, i) => new SceneInput($"Narrazione {i + 1}", d, 5)).ToList(), Now);
        typeof(Script).GetProperty(nameof(Script.Id))!.SetValue(script, id);
        return script;
    }

    private static Script ThreeScenes(int id = 1)
        => NewScript(id, "Pino vola sul bosco.", "Pino atterra nel giardino.", "Pino saluta Briciola.");

    // ---- Posizione e formato del file ----

    [Fact]
    public void TranslationPath_IsStableAndSpecificToTheScript()
    {
        var path = _options.TranslationPathFor(7);

        Assert.Equal(Path.Combine(_dir, "script-7", "visual-descriptions.en.json"), path);
        Assert.Equal(
            Path.GetDirectoryName(_options.OutputPathFor(7, 1)), Path.GetDirectoryName(path)); // accanto alle immagini
        Assert.NotEqual(path, _options.TranslationPathFor(8));
    }

    [Fact]
    public async Task Get_FirstTime_TranslatesSavesAndWritesTheDocumentedFormat()
    {
        var outcome = await Service().GetAsync(ThreeScenes(2));

        Assert.False(outcome.Reused);
        Assert.Equal(1, _text.Calls);

        var json = JsonNode.Parse(await File.ReadAllTextAsync(_options.TranslationPathFor(2)))!.AsObject();
        Assert.Equal(2, json["version"]!.GetValue<int>());
        Assert.Equal(2, json["promptVersion"]!.GetValue<int>());
        Assert.Equal(SceneDescriptionTranslationPrompt.Version, json["promptVersion"]!.GetValue<int>());
        Assert.Equal(2, json["scriptId"]!.GetValue<int>());
        Assert.Matches("^[0-9a-f]{64}$", json["sourceFingerprint"]!.GetValue<string>());
        Assert.NotNull(json["generatedAtUtc"]);
        Assert.Equal("Pino", json["characters"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(TranslationResponses.Pigeon, json["characters"]![0]!["description"]!.GetValue<string>());

        var scenes = json["scenes"]!.AsArray();
        Assert.Equal(3, scenes.Count);
        Assert.Equal(1, scenes[0]!["order"]!.GetValue<int>());
        Assert.Matches("^[0-9a-f]{64}$", scenes[0]!["sourceHash"]!.GetValue<string>());
        Assert.Equal("English 1", scenes[0]!["description"]!.GetValue<string>());
        Assert.Equal("Pino", scenes[0]!["characters"]![0]!.GetValue<string>());
        Assert.Equal(string.Empty, scenes[0]!["colors"]!.GetValue<string>());
        Assert.Equal(string.Empty, scenes[0]!["lighting"]!.GetValue<string>());
        Assert.False(File.Exists(_options.TranslationPathFor(2) + ".tmp"));
    }

    [Fact]
    public async Task Get_SceneWithoutCharactersAndSceneWithSeveral_ArePersistedCorrectly()
    {
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "an empty meadow", Array.Empty<string>(), "completely gray meadow", "dim light"),
                new SceneSpec(2, "the two friends meet", new[] { "Pino", "Briciola" }),
                new SceneSpec(3, "the rabbit waves", new[] { "Briciola" })
            },
            ("Pino", "small pigeon"), ("Briciola", "cream rabbit"));

        await Service().GetAsync(ThreeScenes());
        var read = await _store.ReadAsync(1);

        Assert.Empty(read!.Scenes[0].Characters);
        Assert.Equal("completely gray meadow", read.Scenes[0].Colors);
        Assert.Equal("dim light", read.Scenes[0].Lighting);
        Assert.Equal(new[] { "Pino", "Briciola" }, read.Scenes[1].Characters);
        Assert.Equal(new[] { "Pino", "Briciola" }, read.Characters.Select(c => c.Name).ToArray());
    }

    [Fact]
    public async Task Get_FileOfTheFormerFormat_IsRegeneratedAndOverwrittenWithSchemaTwo()
    {
        var scenes = ThreeScenes();
        var fingerprint = SceneTranslationFingerprint.Compute(
            scenes.Scenes.Select(s => new SceneDescriptionInput(s.Order, s.VisualDescription)).ToList());

        Directory.CreateDirectory(Path.GetDirectoryName(_options.TranslationPathFor(1))!);
        await File.WriteAllTextAsync(_options.TranslationPathFor(1), $$"""
            { "version": 1, "promptVersion": 1, "scriptId": 1,
              "sourceFingerprint": "{{fingerprint}}",
              "generatedAtUtc": "2026-06-01T10:00:00Z", "characters": [],
              "scenes": [ { "order": 1, "sourceHash": "x", "description": "vecchia" } ] }
            """);

        var outcome = await Service().GetAsync(scenes);

        Assert.False(outcome.Reused);
        Assert.Equal(1, _text.Calls);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(_options.TranslationPathFor(1)))!.AsObject();
        Assert.Equal(2, json["version"]!.GetValue<int>());
        Assert.Equal(2, json["promptVersion"]!.GetValue<int>());
    }

    [Fact]
    public async Task Get_UnknownCharacterInTheTranslation_FailsWithoutWritingTheFile()
    {
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "one", new[] { "Fantasma" }),
                new SceneSpec(2, "two"),
                new SceneSpec(3, "three")
            },
            ("Pino", "small pigeon"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => Service().GetAsync(ThreeScenes()));

        Assert.Contains("Fantasma", ex.Message);
        Assert.False(File.Exists(_options.TranslationPathFor(1)));
        Assert.Equal(0, _unloader.Calls);
    }

    [Fact]
    public async Task Get_TranslatesAllScenesInASingleCall()
    {
        await Service().GetAsync(ThreeScenes());

        Assert.Equal(1, _text.Calls);
        Assert.Equal(new[] { 1, 2, 3 }, TranslationResponses.OrdersIn(_text.LastUserPrompt!));
    }

    [Fact]
    public async Task Get_DoesNotModifyTheOriginalDescriptions()
    {
        var script = ThreeScenes();

        await Service().GetAsync(script);

        Assert.Equal("Pino vola sul bosco.", script.Scenes[0].VisualDescription);
    }

    // ---- Riutilizzo e rigenerazione ----

    [Fact]
    public async Task Get_SecondTime_ReusesTheSavedTranslationsWithoutCallingTheModel()
    {
        var first = await Service().GetAsync(ThreeScenes());

        var second = await Service().GetAsync(ThreeScenes());

        Assert.True(second.Reused);
        Assert.Equal(1, _text.Calls);
        Assert.Equal(Flatten(first.File), Flatten(second.File));
    }

    [Fact]
    public async Task Get_ChangedItalianDescription_RegeneratesAndRewritesTheFile()
    {
        var before = await Service().GetAsync(ThreeScenes());
        var edited = NewScript(1, "Pino vola sul bosco.", "DESCRIZIONE MODIFICATA.", "Pino saluta Briciola.");

        var after = await Service().GetAsync(edited);

        Assert.False(after.Reused);
        Assert.Equal(2, _text.Calls);
        Assert.NotEqual(before.File.SourceFingerprint, after.File.SourceFingerprint);
        Assert.Equal(after.File.SourceFingerprint, (await _store.ReadAsync(1))!.SourceFingerprint);
    }

    [Fact]
    public async Task Get_AddedScene_Regenerates()
    {
        await Service().GetAsync(ThreeScenes());

        var outcome = await Service().GetAsync(NewScript(1, "a", "b", "c", "d"));

        Assert.False(outcome.Reused);
        Assert.Equal(4, outcome.File.Scenes.Count);
        Assert.Equal(2, _text.Calls);
    }

    [Theory]
    [InlineData("non è json")]
    [InlineData("""{ "version": 2 }""")]
    [InlineData("""{ "version": 1, "scenes": [], "characters": [], "sourceFingerprint": "x" }""")]
    [InlineData("""{ "version": 99, "scenes": [], "characters": [], "sourceFingerprint": "x" }""")]
    public async Task Get_MissingOrInvalidFile_Regenerates(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_options.TranslationPathFor(1))!);
        await File.WriteAllTextAsync(_options.TranslationPathFor(1), content);

        var outcome = await Service().GetAsync(ThreeScenes());

        Assert.False(outcome.Reused);
        Assert.Equal(1, _text.Calls);
        Assert.True((await _store.ReadAsync(1))!.Scenes.Count == 3);
    }

    [Fact]
    public async Task Get_FileOfAnotherScript_IsNotReused()
    {
        await Service().GetAsync(ThreeScenes(id: 1));
        File.Copy(_options.TranslationPathFor(1), CreateFolderAndGetPath(2));

        var outcome = await Service().GetAsync(ThreeScenes(id: 2));

        Assert.False(outcome.Reused);
        Assert.Equal(2, _text.Calls);
    }

    private string CreateFolderAndGetPath(int scriptId)
    {
        var path = _options.TranslationPathFor(scriptId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    // ---- Errori ----

    [Fact]
    public async Task Get_TranslationFails_ThrowsAndWritesNothing()
    {
        _text.Responder = null;
        _text.Failure = new TextGenerationException("Ollama non raggiungibile");

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => Service().GetAsync(ThreeScenes()));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
        Assert.False(File.Exists(_options.TranslationPathFor(1)));
        Assert.Equal(0, _unloader.Calls);
    }

    [Fact]
    public async Task Get_InvalidTranslation_ThrowsAndKeepsThePreviousFile()
    {
        await Service().GetAsync(ThreeScenes());
        var previous = await File.ReadAllTextAsync(_options.TranslationPathFor(1));
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(new[] { (1, "solo la prima") });

        await Assert.ThrowsAsync<TextGenerationException>(
            () => Service().GetAsync(NewScript(1, "a", "b", "c")));

        Assert.Equal(previous, await File.ReadAllTextAsync(_options.TranslationPathFor(1)));
    }

    [Fact]
    public async Task Get_FileCannotBeSaved_ThrowsExplicitError()
    {
        // Il percorso della cartella dello script è occupato da un file: impossibile creare il file delle traduzioni.
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "script-1"), "occupato");

        await Assert.ThrowsAsync<ImageGenerationException>(() => Service().GetAsync(ThreeScenes()));
    }

    // ---- Memoria: scarico del modello ----

    [Fact]
    public async Task Get_AfterTranslating_UnloadsTheTextModelOnce()
    {
        await Service().GetAsync(ThreeScenes());

        Assert.Equal(1, _unloader.Calls);
    }

    [Fact]
    public async Task Get_WhenReusingTranslations_DoesNotTouchTheTextModel()
    {
        await Service().GetAsync(ThreeScenes());

        await Service().GetAsync(ThreeScenes());

        Assert.Equal(1, _unloader.Calls); // solo dopo la prima traduzione
    }

    [Fact]
    public async Task Get_UnloadingFails_IsNotBlocking()
    {
        _unloader.Failure = new TextGenerationException("Ollama non risponde");

        var outcome = await Service().GetAsync(ThreeScenes());

        Assert.False(outcome.Reused);
        Assert.True(File.Exists(_options.TranslationPathFor(1)));
    }

    [Fact]
    public async Task Get_UnloadDisabledInOptions_DoesNotUnload()
    {
        _ollama.UnloadAfterImageTranslation = false;

        await Service().GetAsync(ThreeScenes());

        Assert.Equal(0, _unloader.Calls);
    }

    [Fact]
    public async Task Get_WithoutAnUnloader_StillWorks()
    {
        var outcome = await Service(withUnloader: false).GetAsync(ThreeScenes());

        Assert.False(outcome.Reused);
    }

    // ---- Store ----

    [Fact]
    public async Task Store_Read_MissingFile_ReturnsNull()
    {
        Assert.Null(await _store.ReadAsync(5));
    }

    [Fact]
    public async Task Store_Save_ThenRead_ReturnsTheSameFile()
    {
        var outcome = await Service().GetAsync(ThreeScenes());

        var read = await _store.ReadAsync(1);

        Assert.NotNull(read);
        Assert.Equal(outcome.File.SourceFingerprint, read.SourceFingerprint);
        Assert.Equal(Flatten(outcome.File), Flatten(read));
        Assert.Equal(DateTimeKind.Utc, read.GeneratedAtUtc.Kind);
    }

    // Le liste dei record si confrontano per riferimento: si appiattisce il contenuto per confrontarlo per valore.
    private static string[] Flatten(SceneTranslationFile file)
        => file.Characters.Select(c => $"C|{c.Name}|{c.Description}")
            .Concat(file.Scenes.Select(s =>
                $"S|{s.Order}|{s.SourceHash}|{string.Join(",", s.Characters)}|{s.Description}|{s.Colors}|{s.Lighting}"))
            .ToArray();
}
