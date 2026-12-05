using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Diagnostics;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Scripting;

/// <summary>
/// Diagnostica temporanea della generazione: registra le risposte originali delle due fasi e le correzioni, senza
/// alterare il risultato della generazione.
/// </summary>
public class ScriptGenerationDiagnosticsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "cf-diag-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private sealed class Recorder : IScriptGenerationDiagnostics
    {
        public List<ScriptGenerationTrace> Traces { get; } = new();

        public void Record(ScriptGenerationTrace trace) => Traces.Add(trace);
    }

    private sealed class Throwing : IScriptGenerationDiagnostics
    {
        public void Record(ScriptGenerationTrace trace) => throw new IOException("disco pieno");
    }

    private sealed class Fixture
    {
        public FakeScriptStore Scripts { get; } = new();
        public FakeTextGenerator Generator { get; } = new();
        public ScriptGenerationService Service { get; }
        public Idea Idea { get; }

        public Fixture(IScriptGenerationDiagnostics? diagnostics, bool approved = true)
        {
            var channels = new FakeChannelStore();
            var ideas = new FakeIdeaStore();
            var formats = new FakeGenerationFormatStore();
            var time = new TestTimeProvider(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
            var channel = channels.AddChannel("Canale riservato");
            Service = new ScriptGenerationService(
                Generator,
                new IdeaService(ideas, channels, time),
                new ChannelService(channels, formats, time),
                new ScriptService(Scripts, ideas, time),
                formats,
                diagnostics);

            Idea = new Idea(channel.Id, "Idea", "Descrizione", time.Now);
            if (approved)
            {
                Idea.SetStatus(IdeaStatus.Approved, time.Now);
            }

            ideas.AddAsync(Idea).GetAwaiter().GetResult();
        }
    }

    // ---- Risposte di prova ----

    private static string Story(string? @event = null) => JsonSerializer.Serialize(new
    {
        title = "Titolo",
        hook = "Hook",
        cast = new object[]
        {
            new { name = "Lilli", identifyingTraits = new[] { "piccione", "grigio" } },
            new { name = "Pippo", identifyingTraits = new[] { "coniglio", "crema" } }
        },
        scenes = Enumerable.Range(1, 5).Select(i => new
        {
            narration = $"Narrazione {i}",
            estimatedDurationSeconds = 6,
            @event = @event ?? $"Evento {i}",
            present = new[] { "Lilli" },
            location = "Prato"
        })
    });

    private static string Scene(string lilliText, string distance = "piano medio", string setting = "Prato aperto")
        => JsonSerializer.Serialize(new
        {
            shot = new { distance, angle = "livello degli occhi", orientation = "frontale" },
            elements = new[] { new { subject = "Lilli", text = lilliText } },
            setting
        });

    // Inquadrature alternate: nessuna anomalia, quindi nessuna correzione.
    private static string Alternating(int n) => n % 2 == 0 ? "campo lungo" : "piano medio";

    private static int SceneNumber(string user) => int.Parse(Regex.Match(user, @"SCENA (\d+) DI").Groups[1].Value);

    private static void UseResponder(Fixture f, Func<int, string> scene, Func<string>? story = null)
        => f.Generator.Responder = (_, user) =>
            user.Contains("REGIA DELLA SCENA", StringComparison.Ordinal) ? scene(SceneNumber(user)) : (story ?? (() => Story()))();

    // ---- Fase 1 e fase 2 ----

    [Fact]
    public async Task Records_TheOriginalPhase1Response_AndEveryPhase2CallExactlyAsReceived()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        UseResponder(f, n => Scene($"vola {n}", Alternating(n)));

        var script = await f.Service.GenerateAsync(f.Idea.Id, default, sourceJobId: 77);

        var trace = Assert.Single(recorder.Traces);
        Assert.Equal(f.Idea.Id, trace.IdeaId);
        Assert.Equal(77, trace.JobId);
        Assert.Equal(script.Id, trace.ScriptId);
        Assert.Equal("saved", trace.Outcome);

        var story = Assert.Single(trace.Story);
        Assert.Equal(1, story.Attempt);
        Assert.Equal(Story(), story.Response);

        Assert.Equal(5, trace.SceneCalls.Count);
        Assert.All(trace.SceneCalls, c => Assert.Equal("initial", c.Kind));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, trace.SceneCalls.Select(c => c.Scene).ToArray());
        Assert.Equal(Scene("vola 3", Alternating(3)), trace.SceneCalls[2].Response);
        Assert.Equal(new[] { "Lilli" }, trace.SceneCalls[0].PresentSent);

        Assert.Equal(5, trace.FinalScenes.Count);
        Assert.Equal(script.Scenes[1].VisualDescription, trace.FinalScenes[1].VisualDescription);
    }

    [Fact]
    public async Task Records_TheStoryRetry_AsASecondAttempt()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        var calls = 0;
        f.Generator.Responder = (_, user) =>
            user.Contains("REGIA DELLA SCENA", StringComparison.Ordinal)
                ? Scene("vola")
                : ++calls == 1 ? Story("") : Story(); // la prima storia non ha eventi → nuovo tentativo

        await f.Service.GenerateAsync(f.Idea.Id);

        var trace = Assert.Single(recorder.Traces);
        Assert.Equal(new[] { 1, 2 }, trace.Story.Select(s => s.Attempt).ToArray());
        Assert.Equal(Story(""), trace.Story[0].Response);
        Assert.Equal(Story(), trace.Story[1].Response);
    }

    // ---- Correzioni ----

    [Fact]
    public async Task Records_ACorrection_WithReasonOriginalResponseAndCorrectedResponse()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        var bad = Scene("guarda Pippo"); // Pippo non è presente nella scena
        var good = Scene("guarda il prato");
        f.Generator.Enqueue(Story()).Enqueue(bad).Enqueue(good);
        f.Generator.Responder = (_, user) => Scene($"vola {SceneNumber(user)}", Alternating(SceneNumber(user)));

        var script = await f.Service.GenerateAsync(f.Idea.Id);

        var trace = Assert.Single(recorder.Traces);
        Assert.Equal(6, trace.SceneCalls.Count); // 5 iniziali + 1 correzione

        var initial = trace.SceneCalls[0];
        var correction = trace.SceneCalls[1];
        Assert.Equal("initial", initial.Kind);
        Assert.Equal(bad, initial.Response);

        Assert.Equal("correction", correction.Kind);
        Assert.Equal(1, correction.Scene);
        Assert.Equal(new[] { "Pippo" }, correction.AbsentNames);
        Assert.Null(correction.RepeatedShot);
        Assert.Equal(bad, correction.OriginalResponse);
        Assert.Equal(good, correction.Response);

        Assert.Contains("guarda il prato", script.Scenes[0].VisualDescription); // vale la risposta corretta
    }

    [Fact]
    public async Task Records_TheRepeatedShotReason_OfACorrection()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        UseResponder(f, _ => Scene("vola")); // stessa inquadratura in tutte le scene

        await f.Service.GenerateAsync(f.Idea.Id);

        var corrections = Assert.Single(recorder.Traces).SceneCalls.Where(c => c.Kind == "correction").ToList();
        Assert.Single(corrections); // la correzione per ripetizione è una sola per script
        Assert.Equal(3, corrections[0].Scene);
        Assert.Equal("piano medio, livello degli occhi, frontale", corrections[0].RepeatedShot);
        Assert.Empty(corrections[0].AbsentNames!);
        Assert.Equal(Scene("vola"), corrections[0].OriginalResponse);
    }

    // ---- Errori ----

    [Fact]
    public async Task ProviderFailureInPhase2_IsRecorded_AndTheExceptionIsUnchanged()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        f.Generator.Enqueue(Story()).Enqueue(Scene("vola")).EnqueueFailure(new TextGenerationException("Ollama non raggiungibile"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => f.Service.GenerateAsync(f.Idea.Id, default, 5));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
        var trace = Assert.Single(recorder.Traces);
        Assert.Null(trace.ScriptId);
        Assert.Equal(5, trace.JobId);
        Assert.StartsWith("failed: TextGenerationException", trace.Outcome);
        Assert.Equal(2, trace.SceneCalls.Count);
        Assert.Null(trace.SceneCalls[1].Response);
        Assert.Equal("Ollama non raggiungibile", trace.SceneCalls[1].Error);
        Assert.Equal(0, f.Scripts.Count);
    }

    [Fact]
    public async Task InvalidJsonInPhase2_IsRecordedExactlyAsReceived()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder);
        f.Generator.Enqueue(Story()).Enqueue("non è json {");

        await Assert.ThrowsAsync<TextGenerationException>(() => f.Service.GenerateAsync(f.Idea.Id));

        var call = Assert.Single(Assert.Single(recorder.Traces).SceneCalls);
        Assert.Equal("non è json {", call.Response);
    }

    [Fact]
    public async Task FailureBeforeAnyModelCall_WritesNoTrace()
    {
        var recorder = new Recorder();
        var f = new Fixture(recorder, approved: false);

        await Assert.ThrowsAsync<ScriptValidationException>(() => f.Service.GenerateAsync(f.Idea.Id));

        Assert.Empty(recorder.Traces);
        Assert.Equal(0, f.Generator.Calls);
    }

    // ---- La generazione non cambia ----

    [Fact]
    public async Task Diagnostics_DoNotChangeTheGeneration_SameResultSameRequests()
    {
        var withDiag = new Fixture(new Recorder());
        var without = new Fixture(null);
        foreach (var f in new[] { withDiag, without })
        {
            f.Generator.Enqueue(Story()).Enqueue(Scene("guarda Pippo")).Enqueue(Scene("guarda il prato"));
            f.Generator.Responder = (_, user) => Scene($"vola {SceneNumber(user)}", n(user));
        }

        static string n(string user) => SceneNumber(user) % 2 == 0 ? "campo lungo" : "piano medio";

        var a = await withDiag.Service.GenerateAsync(withDiag.Idea.Id);
        var b = await without.Service.GenerateAsync(without.Idea.Id);

        Assert.Equal(b.Title, a.Title);
        Assert.Equal(b.Hook, a.Hook);
        Assert.Equal(b.Scenes.Select(s => (s.Narration, s.VisualDescription, s.EstimatedDurationSeconds)),
            a.Scenes.Select(s => (s.Narration, s.VisualDescription, s.EstimatedDurationSeconds)));
        Assert.Equal(without.Generator.Calls, withDiag.Generator.Calls);
        Assert.Equal(without.Generator.UserPrompts, withDiag.Generator.UserPrompts);
        Assert.Equal(without.Generator.SystemPrompts, withDiag.Generator.SystemPrompts);
        Assert.Equal(without.Generator.Schemas, withDiag.Generator.Schemas);
        Assert.Equal(without.Generator.OptionsList, withDiag.Generator.OptionsList);
    }

    [Fact]
    public async Task AFailingDiagnostics_NeverBreaksTheGeneration()
    {
        var f = new Fixture(new Throwing());
        UseResponder(f, n => Scene($"vola {n}", Alternating(n)));

        var script = await f.Service.GenerateAsync(f.Idea.Id);

        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal(1, f.Scripts.Count);
    }

    [Fact]
    public async Task AFailingDiagnostics_DoesNotHideTheOriginalError()
    {
        var f = new Fixture(new Throwing());
        f.Generator.Enqueue(Story()).EnqueueFailure(new TextGenerationException("errore vero"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => f.Service.GenerateAsync(f.Idea.Id));

        Assert.Equal("errore vero", ex.Message);
    }

    [Fact]
    public async Task WithoutDiagnostics_TheServiceWorksAsBefore()
    {
        var f = new Fixture(null);
        UseResponder(f, n => Scene($"vola {n}", Alternating(n)));

        var script = await f.Service.GenerateAsync(f.Idea.Id);

        Assert.Equal(5, script.Scenes.Count);
        Assert.Equal(6, f.Generator.Calls);
    }

    // ---- File locali ----

    [Fact]
    public async Task FileDiagnostics_WriteOneJsonFilePerGeneration_NamedWithJobAndScript()
    {
        var f = new Fixture(new FileScriptGenerationDiagnostics(_directory));
        f.Generator.Enqueue(Story()).Enqueue(Scene("guarda Pippo")).Enqueue(Scene("guarda il prato"));
        f.Generator.Responder = (_, user) => Scene($"vola {SceneNumber(user)}", Alternating(SceneNumber(user)));

        var script = await f.Service.GenerateAsync(f.Idea.Id, default, 77);

        var file = Assert.Single(Directory.GetFiles(_directory));
        Assert.Matches($@"^\d{{8}}-\d{{6}}_job77_script{script.Id}\.json$", Path.GetFileName(file));

        var root = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, root["format"]!.GetValue<int>());
        Assert.Equal(f.Idea.Id, root["ideaId"]!.GetValue<int>());
        Assert.Equal(77, root["jobId"]!.GetValue<int>());
        Assert.Equal(script.Id, root["scriptId"]!.GetValue<int>());
        Assert.Equal("saved", root["outcome"]!.GetValue<string>());

        // Fase 1: risposta originale leggibile come JSON, con present, location ed event.
        var scene1 = root["story"]![0]!["response"]!["scenes"]![0]!;
        Assert.Equal("Evento 1", scene1["event"]!.GetValue<string>());
        Assert.Equal("Lilli", scene1["present"]![0]!.GetValue<string>());
        Assert.Equal("Prato", scene1["location"]!.GetValue<string>());

        // Fase 2: shot, elements e setting originali; poi la correzione con motivo, originale e corretta.
        var first = root["sceneCalls"]![0]!;
        Assert.Equal("initial", first["kind"]!.GetValue<string>());
        Assert.Equal("piano medio", first["response"]!["shot"]!["distance"]!.GetValue<string>());
        Assert.Equal("guarda Pippo", first["response"]!["elements"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("Prato aperto", first["response"]!["setting"]!.GetValue<string>());

        var correction = root["sceneCalls"]![1]!;
        Assert.Equal("correction", correction["kind"]!.GetValue<string>());
        Assert.Equal("Pippo", correction["correction"]!["absentNames"]![0]!.GetValue<string>());
        Assert.Equal("guarda Pippo", correction["correction"]!["originalResponse"]!["elements"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("guarda il prato", correction["response"]!["elements"]![0]!["text"]!.GetValue<string>());

        Assert.Equal(5, root["finalScenes"]!.AsArray().Count);
        Assert.Equal(script.Scenes[0].VisualDescription, root["finalScenes"]![0]!["visualDescription"]!.GetValue<string>());
    }

    [Fact]
    public async Task FileDiagnostics_DoNotRecordPromptsChannelDataOrConfiguration()
    {
        var f = new Fixture(new FileScriptGenerationDiagnostics(_directory));
        UseResponder(f, n => Scene($"vola {n}", Alternating(n)));

        await f.Service.GenerateAsync(f.Idea.Id, default, 1);

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_directory)));
        foreach (var forbidden in new[]
                 {
                     "Canale riservato", "CONTESTO EDITORIALE", "VINCOLI DI FORMATO", "REGIA", "Nicchia", "Tono",
                     "Sei uno sceneggiatore", "ollama", "qwen", "num_ctx", "http"
                 })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task FileDiagnostics_FailedGeneration_IsWrittenWithoutScriptId_AndKeepsUnparsableTextAsText()
    {
        var f = new Fixture(new FileScriptGenerationDiagnostics(_directory));
        f.Generator.Enqueue(Story()).Enqueue("non è json {");

        await Assert.ThrowsAsync<TextGenerationException>(() => f.Service.GenerateAsync(f.Idea.Id));

        var file = Assert.Single(Directory.GetFiles(_directory));
        Assert.Matches(@"_jobnone_scriptnone\.json$", file);

        var root = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Null(root["scriptId"]);
        Assert.Null(root["jobId"]);
        Assert.StartsWith("failed: TextGenerationException", root["outcome"]!.GetValue<string>());
        var call = root["sceneCalls"]![0]!;
        Assert.Null(call["response"]);
        Assert.Equal("non è json {", call["responseText"]!.GetValue<string>());
    }

    [Fact]
    public void FileDiagnostics_NeverOverwriteAnExistingFile_AndCreateTheDirectory()
    {
        var diagnostics = new FileScriptGenerationDiagnostics(Path.Combine(_directory, "nuova", "cartella"));
        var trace = new ScriptGenerationTrace(1, 2) { ScriptId = 3, Outcome = "saved" };
        trace.Story.Add(new StoryResponseTrace(1, "{}", null));

        diagnostics.Record(trace);
        diagnostics.Record(trace);

        var files = Directory.GetFiles(Path.Combine(_directory, "nuova", "cartella"));
        Assert.Equal(2, files.Length);
        Assert.Equal(2, files.Select(Path.GetFileName).Distinct().Count());
    }
}