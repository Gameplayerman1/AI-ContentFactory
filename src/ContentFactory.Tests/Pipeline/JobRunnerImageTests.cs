using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Images;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Infrastructure.Jobs;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContentFactory.Tests.Pipeline;

public sealed class JobRunnerImageTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private const string Pigeon = TranslationResponses.Pigeon;

    private readonly FakeImageGenerator _generator = new();
    private readonly FakeTextGenerator _text = new();
    private readonly FakeModelUnloader _unloader = new();
    private readonly ComfyUiOptions _options;
    private readonly JobRunnerService _runner;
    private readonly string _dir;

    public JobRunnerImageTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cf-image-tests-" + Guid.NewGuid().ToString("N"));
        _options = new ComfyUiOptions { ImagesDirectory = _dir };

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<ContentDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<IChannelStore, ChannelStore>();
        services.AddScoped<IIdeaStore, IdeaStore>();
        services.AddScoped<IScriptStore, ScriptStore>();
        services.AddScoped<IJobStore, JobStore>();
        services.AddScoped<IGenerationFormatStore, GenerationFormatStore>();
        services.AddScoped<ChannelService>();
        services.AddScoped<IdeaService>();
        services.AddScoped<ScriptService>();
        services.AddScoped<JobService>();
        services.AddScoped<ScriptGenerationService>();
        services.AddSingleton<ITextGenerator>(_text);
        services.AddSingleton<IModelUnloader>(_unloader);
        services.AddSingleton(new OllamaOptions());
        services.AddLogging();
        services.AddSingleton(_options);
        services.AddSingleton<SceneImageMetadataStore>();
        services.AddSingleton<SceneTranslationStore>();
        services.AddScoped<SceneDescriptionTranslator>();
        services.AddScoped<SceneTranslationService>();
        services.AddScoped<IVisualProfileStore, VisualProfileStore>();
        services.AddScoped<VisualProfileService>();
        services.AddScoped<ScriptVisualService>();
        services.AddSingleton<IImageGenerator>(_generator);

        _provider = services.BuildServiceProvider();

        // Traduzione di prova (schema v2): personaggio "Pino" in ogni scena e azione "English N".
        // Il prompt è "<descrizione canonica>, English N" seguito da palette, luce, stile e tecnica del profilo.
        _text.Responder = (_, user) => TranslationResponses.ForPrompt(user);

        using (var scope = _provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ContentDbContext>().Database.EnsureCreated();
        }

        _runner = new JobRunnerService(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<JobRunnerService>.Instance);
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();

        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessNext_GeneratesOneImagePerSceneWithPathsAndSeeds()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 3);

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Succeeded, saved.Status);
        Assert.Equal(scriptId, saved.ResultId);
        Assert.Equal(3, _generator.Calls.Count);

        for (var i = 1; i <= 3; i++)
        {
            var call = _generator.Calls[i - 1];
            // Il soggetto è la descrizione inglese, non quella italiana ("Visuale {i}").
            Assert.Equal($"{Pigeon}, English {i}", call.Prompt);
            Assert.Equal((long)scriptId * 1000 + i, call.Seed);
            Assert.Equal(Path.Combine(_dir, $"script-{scriptId}", $"scene-{i}.png"), call.Path);
            Assert.True(File.Exists(call.Path));
        }
    }

    [Fact]
    public async Task ProcessNext_GeneratorFailsOnSecondScene_MarksFailedAndKeepsFirstImage()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 3);
        _generator.FailOnCall = 2;

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("ComfyUI non raggiungibile", saved.Error);
        Assert.Equal(2, _generator.Calls.Count);
        Assert.True(File.Exists(_options.OutputPathFor(scriptId, 1)));
        Assert.False(File.Exists(_options.OutputPathFor(scriptId, 2)));
    }

    [Fact]
    public async Task ProcessNext_ScriptNoLongerApproved_MarksFailedWithoutGenerating()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 1);
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ScriptService>()
                .SetStatusAsync(scriptId, ScriptStatus.Rejected);
        }

        Assert.True(await _runner.ProcessNextAsync());

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Empty(_generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_RetryAfterFailure_RegeneratesViaNewJob()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 2);
        _generator.FailOnCall = 1;
        await _runner.ProcessNextAsync();
        Assert.Equal(JobStatus.Failed, (await GetJobAsync(job.Id)).Status);

        _generator.FailOnCall = null;
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<JobService>().EnqueueGenerateImagesAsync(scriptId);
        }

        Assert.True(await _runner.ProcessNextAsync());

        Assert.Equal(3, _generator.Calls.Count);
        Assert.True(File.Exists(_options.OutputPathFor(scriptId, 2)));
    }

    // ---- Prompt e negative prompt ----

    [Fact]
    public async Task ProcessNext_ScriptWithoutProfile_SendsSubjectAndNeutralDefaultNegative()
    {
        await SeedJobAsync(sceneCount: 1);

        await _runner.ProcessNextAsync();

        var call = Assert.Single(_generator.Calls);
        Assert.Equal($"{Pigeon}, English 1", call.Prompt);
        Assert.Equal(_options.NegativePrompt, call.NegativePrompt);
        Assert.DoesNotContain("photorealistic", call.NegativePrompt);
    }

    [Fact]
    public async Task ProcessNext_ScriptWithProfile_ComposesPromptFromSnapshotAndUsesProfileNegative()
    {
        await SeedJobAsync(sceneCount: 2, withProfile: true);

        await _runner.ProcessNextAsync();

        Assert.Equal(2, _generator.Calls.Count);
        Assert.Equal(
            $"{Pigeon}, English 1, pastel palette, warm light, watercolor illustration, soft brush",
            _generator.Calls[0].Prompt);
        Assert.Equal(
            $"{Pigeon}, English 2, pastel palette, warm light, watercolor illustration, soft brush",
            _generator.Calls[1].Prompt);
        Assert.All(_generator.Calls, c => Assert.Equal("dark, text", c.NegativePrompt)); // il profilo ha la priorità
    }

    [Fact]
    public async Task ProcessNext_StyleSuffixFromConfiguration_IsAppendedLast()
    {
        _options.StylePromptSuffix = "high detail";
        await SeedJobAsync(sceneCount: 1, withProfile: true);

        await _runner.ProcessNextAsync();

        Assert.Equal(
            $"{Pigeon}, English 1, pastel palette, warm light, watercolor illustration, soft brush, high detail",
            Assert.Single(_generator.Calls).Prompt);
    }

    // ---- Metadati ----

    [Fact]
    public async Task ProcessNext_WritesMetadataForEveryGeneratedImage()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 2, withProfile: true);

        await _runner.ProcessNextAsync();

        var metadata = _provider.GetRequiredService<SceneImageMetadataStore>();
        for (var order = 1; order <= 2; order++)
        {
            var record = await metadata.ReadAsync(scriptId, order);
            var call = _generator.Calls[order - 1];

            Assert.NotNull(record);
            Assert.Equal(call.Prompt, record.PositivePrompt);
            Assert.Equal(call.NegativePrompt, record.NegativePrompt);
            Assert.Equal(call.Seed, record.Seed);
            Assert.Equal(0, record.Attempt);
            Assert.Equal(SceneImageFingerprint.PipelineVersion, record.PipelineVersion);
            Assert.Equal(3, record.PipelineVersion);
            // La descrizione inglese registrata è la parte di scena del prompt (senza stile e tecnica).
            Assert.Equal($"{Pigeon}, English {order}, pastel palette, warm light", record.EnglishDescription);
            Assert.Equal("Acquerello", record.ProfileName);
            Assert.Equal(new FileInfo(call.Path).Length, record.ImageLength);

            var expected = SceneImageFingerprint.Compute(
                $"Visuale {order}",
                new VisualSnapshot("Acquerello", "watercolor illustration", "soft brush", "pastel palette", "warm light", "dark, text"),
                SceneImageMetadataStore.SettingsFrom(_options),
                new ImagePrompt(call.Prompt, call.NegativePrompt));
            Assert.Equal(expected.Fingerprint, record.Fingerprint);
            Assert.Equal(expected.Prompt, record.PromptHash);
        }
    }

    [Fact]
    public async Task ProcessNext_ExistingCompleteImage_IsNeitherRegeneratedNorGivenMetadata()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 3);
        var existingPath = _options.OutputPathFor(scriptId, 1);
        var existing = ValidPng(fill: 77);
        Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
        await File.WriteAllBytesAsync(existingPath, existing);

        await _runner.ProcessNextAsync();

        Assert.Equal(2, _generator.Calls.Count); // solo scene 2 e 3
        Assert.Equal(existing, await File.ReadAllBytesAsync(existingPath));
        Assert.False(File.Exists(_options.MetadataPathFor(scriptId, 1)));
        Assert.True(File.Exists(_options.MetadataPathFor(scriptId, 2)));
        Assert.True(File.Exists(_options.MetadataPathFor(scriptId, 3)));
    }

    [Fact]
    public async Task ProcessNext_ExistingImageWithOldMetadata_LeavesBothUntouched()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 1, withProfile: true);
        var imagePath = _options.OutputPathFor(scriptId, 1);
        var metadataPath = _options.MetadataPathFor(scriptId, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
        await File.WriteAllBytesAsync(imagePath, ValidPng(fill: 5));
        await File.WriteAllTextAsync(metadataPath, """{ "version": 1, "fingerprint": "vecchia" }""");

        await _runner.ProcessNextAsync();

        Assert.Empty(_generator.Calls);
        Assert.Equal(0, _text.Calls); // nessuna immagine mancante: nessuna traduzione
        Assert.Equal(ValidPng(fill: 5), await File.ReadAllBytesAsync(imagePath));
        Assert.Equal("""{ "version": 1, "fingerprint": "vecchia" }""", await File.ReadAllTextAsync(metadataPath));
    }

    // ---- Traduzione delle descrizioni ----

    [Fact]
    public async Task ProcessNext_TranslatesAllScenesInOneCall_EvenWhenOnlySomeImagesAreMissing()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 3);
        var existing = _options.OutputPathFor(scriptId, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllBytesAsync(existing, ValidPng(fill: 9));

        await _runner.ProcessNextAsync();

        Assert.Equal(1, _text.Calls);
        Assert.Equal(new[] { 1, 2, 3 }, TranslationResponses.OrdersIn(_text.LastUserPrompt!));
        Assert.Equal(2, _generator.Calls.Count); // solo le scene 2 e 3
    }

    [Fact]
    public async Task ProcessNext_SavesTheTranslationsInTheScriptFolder()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 2);

        await _runner.ProcessNextAsync();

        var file = await _provider.GetRequiredService<SceneTranslationStore>().ReadAsync(scriptId);
        Assert.NotNull(file);
        Assert.Equal(_options.TranslationPathFor(scriptId), Path.Combine(_dir, $"script-{scriptId}", "visual-descriptions.en.json"));
        Assert.Equal(scriptId, file.ScriptId);
        Assert.Equal(new[] { 1, 2 }, file.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal(2, file.Version);
        Assert.Equal(2, file.PromptVersion);
        Assert.Equal("English 1", file.ImageContentFor(1)!.Description);
        Assert.Equal(Pigeon, Assert.Single(file.ImageContentFor(1)!.Characters).Description);
        Assert.Equal("English 1", file.SceneFor(1)!.Description);
        Assert.Equal(new[] { "Pino" }, file.SceneFor(1)!.Characters);
        Assert.Equal("Pino", Assert.Single(file.Characters).Name);
    }

    [Fact]
    public async Task ProcessNext_ComposesTheStructuredScene_CharactersActionColorsLighting_AndSceneWithoutCharacters()
    {
        await SeedJobAsync(sceneCount: 2);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "the two friends talk in a garden", new[] { "Pino", "Briciola" },
                    "completely gray garden", "dim evening light"),
                new SceneSpec(2, "an empty meadow")
            },
            ("Pino", "small pigeon, pearl-grey feathers"), ("Briciola", "cream rabbit, blue bow"));

        await _runner.ProcessNextAsync();

        Assert.Equal(
            "small pigeon, pearl-grey feathers. cream rabbit, blue bow, the two friends talk in a garden, " +
            "completely gray garden, dim evening light",
            _generator.Calls[0].Prompt);
        Assert.Equal("an empty meadow", _generator.Calls[1].Prompt);
    }

    [Fact]
    public async Task ProcessNext_CharactersOfTheCatalogThatAreNotInTheScene_AreNotInThePrompt()
    {
        await SeedJobAsync(sceneCount: 2);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "the pigeon flies", new[] { "Pino" }),
                new SceneSpec(2, "the rabbit waves", new[] { "Briciola" })
            },
            ("Pino", "small pigeon, pearl-grey feathers"), ("Briciola", "cream rabbit, blue bow"));

        await _runner.ProcessNextAsync();

        Assert.Equal("small pigeon, pearl-grey feathers, the pigeon flies", _generator.Calls[0].Prompt);
        Assert.Equal("cream rabbit, blue bow, the rabbit waves", _generator.Calls[1].Prompt);
    }

    [Fact]
    public async Task ProcessNext_SceneWithThreeCharacters_UsesConciseDescriptions()
    {
        await SeedJobAsync(sceneCount: 1);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[] { new SceneSpec(1, "they meet", new[] { "A", "B", "C" }) },
            ("A", "red fox, white tail, green scarf, black ears"),
            ("B", "blue whale, white belly, small eye, long fin"),
            ("C", "grey mouse, round ears, tiny hat, long tail"));

        await _runner.ProcessNextAsync();

        Assert.Equal(
            "red fox, white tail, green scarf. blue whale, white belly, small eye. grey mouse, round ears, tiny hat, they meet",
            Assert.Single(_generator.Calls).Prompt);
    }

    [Fact]
    public async Task ProcessNext_SceneColorsAndLighting_ReplaceTheProfilePaletteAndLighting()
    {
        await SeedJobAsync(sceneCount: 1, withProfile: true);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[] { new SceneSpec(1, "stands in a garden", new[] { "Pino" }, "completely gray garden", "dim evening light") },
            ("Pino", "small pigeon, pearl-grey feathers"));

        await _runner.ProcessNextAsync();

        var prompt = Assert.Single(_generator.Calls).Prompt;
        Assert.Equal(
            "small pigeon, pearl-grey feathers, stands in a garden, completely gray garden, dim evening light, " +
            "watercolor illustration, soft brush",
            prompt);
        Assert.DoesNotContain("pastel palette", prompt);
        Assert.DoesNotContain("warm light", prompt);
    }

    [Fact]
    public async Task ProcessNext_SceneWithoutColorsAndLighting_FallsBackToTheProfileDefaults()
    {
        await SeedJobAsync(sceneCount: 1, withProfile: true);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(
            new[] { new SceneSpec(1, "stands in a garden", new[] { "Pino" }) },
            ("Pino", "small pigeon, pearl-grey feathers"));

        await _runner.ProcessNextAsync();

        Assert.Equal(
            "small pigeon, pearl-grey feathers, stands in a garden, pastel palette, warm light, " +
            "watercolor illustration, soft brush",
            Assert.Single(_generator.Calls).Prompt);
    }

    [Fact]
    public async Task ProcessNext_TranslationFileOfTheFormerFormat_IsRegeneratedOnlyWhenImagesAreMissing()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 1);
        var path = _options.TranslationPathFor(scriptId);
        const string legacy = """{ "version": 1, "promptVersion": 1, "scriptId": 1, "sourceFingerprint": "x", "characters": [], "scenes": [] }""";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, legacy);

        await _runner.ProcessNextAsync();

        Assert.Equal(1, _text.Calls); // il file del formato precedente non è riutilizzabile
        Assert.Equal(2, (await _provider.GetRequiredService<SceneTranslationStore>().ReadAsync(scriptId))!.Version);
    }

    [Fact]
    public async Task ProcessNext_TranslationFileOfTheFormerFormat_IsLeftAloneWhenNoImageIsMissing()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 1);
        var imagePath = _options.OutputPathFor(scriptId, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
        await File.WriteAllBytesAsync(imagePath, ValidPng(fill: 4));
        var path = _options.TranslationPathFor(scriptId);
        const string legacy = """{ "version": 1, "promptVersion": 1, "scriptId": 1 }""";
        await File.WriteAllTextAsync(path, legacy);

        await _runner.ProcessNextAsync();

        Assert.Equal(0, _text.Calls);
        Assert.Empty(_generator.Calls);
        Assert.Equal(legacy, await File.ReadAllTextAsync(path)); // nessuna riscrittura se non serve generare
    }

    [Fact]
    public async Task ProcessNext_KeepsTheOriginalItalianDescriptions()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 2);

        await _runner.ProcessNextAsync();

        using var scope = _provider.CreateScope();
        var script = await scope.ServiceProvider.GetRequiredService<ScriptService>().GetAsync(scriptId);
        Assert.Equal(new[] { "Visuale 1", "Visuale 2" }, script!.Scenes.Select(s => s.VisualDescription).ToArray());
    }

    [Fact]
    public async Task ProcessNext_ResumedJob_ReusesTheSavedTranslationsWithoutAskingTheModelAgain()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 3);
        _generator.FailOnCall = 2;
        await _runner.ProcessNextAsync();
        Assert.Equal(JobStatus.Failed, (await GetJobAsync(job.Id)).Status);
        Assert.Equal(1, _text.Calls);

        _generator.FailOnCall = null;
        using (var scope = _provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<JobService>().EnqueueGenerateImagesAsync(scriptId);
        }

        await _runner.ProcessNextAsync();

        Assert.Equal(1, _text.Calls); // nessuna nuova traduzione alla ripresa
        Assert.Equal(1, _unloader.Calls);
        Assert.Equal(4, _generator.Calls.Count); // scena 1 + scena 2 (fallita) nel primo job; scene 2 e 3 nel secondo
        Assert.True(File.Exists(_options.OutputPathFor(scriptId, 3)));
        Assert.Equal($"{Pigeon}, English 3", _generator.Calls[^1].Prompt);
    }

    [Fact]
    public async Task ProcessNext_TranslationFails_FailsTheJobWithoutGeneratingAnyImageOrFallingBackToItalian()
    {
        var (job, scriptId) = await SeedJobAsync(sceneCount: 2);
        _text.Responder = null;
        _text.Failure = new TextGenerationException("Ollama non raggiungibile");

        await _runner.ProcessNextAsync();

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("Ollama non raggiungibile", saved.Error);
        Assert.Empty(_generator.Calls);
        Assert.False(File.Exists(_options.TranslationPathFor(scriptId)));
        Assert.False(File.Exists(_options.OutputPathFor(scriptId, 1)));
        Assert.False(File.Exists(_options.MetadataPathFor(scriptId, 1)));
        Assert.Equal(0, _unloader.Calls);
    }

    [Fact]
    public async Task ProcessNext_InvalidTranslation_FailsTheJobExplicitly()
    {
        var (job, _) = await SeedJobAsync(sceneCount: 3);
        _text.Responder = null;
        _text.Response = TranslationResponses.Json(new[] { (1, "solo la prima") });

        await _runner.ProcessNextAsync();

        var saved = await GetJobAsync(job.Id);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.Contains("traduzione", saved.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_generator.Calls);
    }

    [Fact]
    public async Task ProcessNext_UnloadsTheTextModelAfterTranslatingAndBeforeTheFirstImage()
    {
        await SeedJobAsync(sceneCount: 2);
        var imagesWhenUnloaded = -1;
        _unloader.OnUnload = () => imagesWhenUnloaded = _generator.Calls.Count;

        await _runner.ProcessNextAsync();

        Assert.Equal(1, _unloader.Calls);
        Assert.Equal(0, imagesWhenUnloaded);
    }

    [Fact]
    public async Task ProcessNext_UnloadFailure_DoesNotStopImageGeneration()
    {
        var (job, _) = await SeedJobAsync(sceneCount: 2);
        _unloader.Failure = new TextGenerationException("Ollama non risponde");

        await _runner.ProcessNextAsync();

        Assert.Equal(JobStatus.Succeeded, (await GetJobAsync(job.Id)).Status);
        Assert.Equal(2, _generator.Calls.Count);
    }

    [Fact]
    public async Task ProcessNext_TruncatedImage_IsRegeneratedAndGetsMetadata()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 1);
        var imagePath = _options.OutputPathFor(scriptId, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
        await File.WriteAllBytesAsync(imagePath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2 });

        await _runner.ProcessNextAsync();

        Assert.Single(_generator.Calls);
        Assert.True(ComfyUiImageGenerator.IsCompletePng(imagePath));
        Assert.NotNull(await _provider.GetRequiredService<SceneImageMetadataStore>().ReadAsync(scriptId, 1));
    }

    [Fact]
    public async Task ProcessNext_GenerationFails_LeavesNoMetadataForThatScene()
    {
        var (_, scriptId) = await SeedJobAsync(sceneCount: 3);
        _generator.FailOnCall = 2;

        await _runner.ProcessNextAsync();

        Assert.True(File.Exists(_options.MetadataPathFor(scriptId, 1)));
        Assert.False(File.Exists(_options.MetadataPathFor(scriptId, 2)));
        Assert.False(File.Exists(_options.MetadataPathFor(scriptId, 3)));
    }

    // ---- Helper ----

    private static byte[] ValidPng(byte fill = 1)
    {
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var trailer = new byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

        return signature.Concat(Enumerable.Repeat(fill, 16)).Concat(trailer).ToArray();
    }

    private async Task<(PipelineJob Job, int ScriptId)> SeedJobAsync(int sceneCount, bool withProfile = false)
    {
        using var scope = _provider.CreateScope();
        var sp = scope.ServiceProvider;

        var channel = await sp.GetRequiredService<ChannelService>()
            .CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it");

        var ideas = sp.GetRequiredService<IdeaService>();
        var idea = await ideas.CreateAsync(channel.Id, "Idea", "Descrizione");
        await ideas.SetStatusAsync(idea.Id, IdeaStatus.Approved);

        var scenes = Enumerable.Range(1, sceneCount)
            .Select(i => new SceneInput($"Narrazione {i}", $"Visuale {i}", 5))
            .ToList();

        var scripts = sp.GetRequiredService<ScriptService>();
        var script = await scripts.CreateAsync(idea.Id, "Titolo", null, scenes);

        if (withProfile)
        {
            var profile = await sp.GetRequiredService<VisualProfileService>().CreateAsync(
                "Acquerello", "watercolor illustration", "soft brush", "pastel palette", "warm light", "dark, text");
            await sp.GetRequiredService<ScriptVisualService>().SetVisualProfileAsync(script.Id, profile.Id);
        }

        await scripts.SetStatusAsync(script.Id, ScriptStatus.Approved);

        var job = await sp.GetRequiredService<JobService>().EnqueueGenerateImagesAsync(script.Id);
        return (job, script.Id);
    }

    private async Task<PipelineJob> GetJobAsync(int id)
    {
        using var scope = _provider.CreateScope();
        var job = await scope.ServiceProvider.GetRequiredService<JobService>().GetAsync(id);
        return job ?? throw new InvalidOperationException($"Job {id} non trovato.");
    }
}