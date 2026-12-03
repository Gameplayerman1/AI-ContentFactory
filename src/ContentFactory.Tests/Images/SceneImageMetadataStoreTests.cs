using System.Text.Json.Nodes;
using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

public sealed class SceneImageMetadataStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cf-meta-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ComfyUiOptions _options;
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly SceneImageMetadataStore _store;

    private static readonly VisualSnapshot Visual =
        new("Acquerello", "watercolor", "soft brush", "pastel", "warm light", "dark");

    private static readonly ImagePrompt Prompt =
        new("a bear, watercolor, soft brush, pastel, warm light", "dark");

    public SceneImageMetadataStoreTests()
    {
        _options = new ComfyUiOptions { ImagesDirectory = _dir, Width = 832, Height = 1472 };
        _store = new SceneImageMetadataStore(_options, _time);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string WriteImage(int scriptId = 1, int order = 1, byte fill = 3)
    {
        var path = _options.OutputPathFor(scriptId, order);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var trailer = new byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };
        File.WriteAllBytes(path, signature.Concat(Enumerable.Repeat(fill, 40)).Concat(trailer).ToArray());
        return path;
    }

    // ---- Percorsi ----

    [Fact]
    public void MetadataPath_IsNextToTheImage()
    {
        Assert.Equal(
            Path.Combine(_dir, "script-4", "scene-2.meta.json"),
            _options.MetadataPathFor(4, 2));
        Assert.Equal(
            Path.GetDirectoryName(_options.OutputPathFor(4, 2)),
            Path.GetDirectoryName(_options.MetadataPathFor(4, 2)));
    }

    // ---- Salvataggio ----

    [Fact]
    public async Task Save_RecordsHowTheImageWasGenerated()
    {
        var imagePath = WriteImage(scriptId: 7, order: 3);

        var record = await _store.SaveAsync(7, 3, "Un orso", Visual, Prompt, seed: 7003, attempt: 0);

        var expected = SceneImageFingerprint.Compute(
            "Un orso", Visual, SceneImageMetadataStore.SettingsFrom(_options), Prompt);

        Assert.Equal(SceneImageRecord.CurrentVersion, record.Version);
        Assert.Equal(SceneImageFingerprint.PipelineVersion, record.PipelineVersion);
        Assert.Equal(expected.Fingerprint, record.Fingerprint);
        Assert.Equal(expected.Description, record.DescriptionHash);
        Assert.Equal(expected.Profile, record.ProfileHash);
        Assert.Equal(expected.Settings, record.SettingsHash);
        Assert.Equal(expected.Prompt, record.PromptHash);
        Assert.Equal(Prompt.Positive, record.PositivePrompt);
        Assert.Equal(Prompt.Negative, record.NegativePrompt);
        Assert.Equal("Acquerello", record.ProfileName);
        Assert.Equal(7003, record.Seed);
        Assert.Equal(0, record.Attempt);
        Assert.Equal(_time.Now, record.GeneratedAtUtc);
        Assert.Equal(new FileInfo(imagePath).Length, record.ImageLength);
        Assert.Equal(new FileInfo(imagePath).LastWriteTimeUtc, record.ImageLastWriteUtc);
    }

    [Fact]
    public async Task Save_ThenRead_ReturnsTheSameRecord()
    {
        WriteImage();

        var saved = await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, seed: 1001, attempt: 2);
        var read = await _store.ReadAsync(1, 1);

        Assert.Equal(saved, read);
        Assert.Equal(DateTimeKind.Utc, read!.GeneratedAtUtc.Kind);
    }

    [Fact]
    public async Task Save_RecordsTheEnglishDescriptionActuallyUsedAndKeepsTheFingerprintOnTheOriginalOne()
    {
        WriteImage();

        var withEnglish = await _store.SaveAsync(
            1, 1, "Un orso", Visual, Prompt, 1001, 0, englishDescription: "a bear in a forest");
        var read = await _store.ReadAsync(1, 1);

        Assert.Equal("a bear in a forest", withEnglish.EnglishDescription);
        Assert.Equal("a bear in a forest", read!.EnglishDescription);

        // L'impronta dipende dalla descrizione originale, non dalla traduzione.
        var withoutEnglish = await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0);
        Assert.Equal(withEnglish.Fingerprint, withoutEnglish.Fingerprint);
        Assert.Null(withoutEnglish.EnglishDescription);
    }

    [Fact]
    public async Task Save_RecordsTheEstimatedTokensWhenGivenAndNullOtherwise()
    {
        WriteImage();

        var with = await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0, estimatedTokens: 123);
        var read = await _store.ReadAsync(1, 1);
        var without = await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0);

        Assert.Equal(123, with.EstimatedTokens);
        Assert.Equal(123, read!.EstimatedTokens);
        Assert.Null(without.EstimatedTokens);
        Assert.Equal(with.Fingerprint, without.Fingerprint); // il dato è solo di audit
    }

    [Fact]
    public async Task Save_RecordsTheSceneTokenEstimateSeparatelyFromTheFullPromptEstimate()
    {
        WriteImage();

        var with = await _store.SaveAsync(
            1, 1, "Un orso", Visual, Prompt, 1001, 0, estimatedTokens: 123, estimatedSceneTokens: 45);
        var read = await _store.ReadAsync(1, 1);
        var without = await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0, estimatedTokens: 123);

        Assert.Equal(123, read!.EstimatedTokens);
        Assert.Equal(45, read.EstimatedSceneTokens);
        Assert.Null(without.EstimatedSceneTokens);
        Assert.Equal(with.Fingerprint, without.Fingerprint); // dati solo di audit
    }

    [Fact]
    public async Task Read_RecordWrittenByThePreviousPipeline_StillReadsWithoutEnglishDescription()
    {
        WriteImage();
        await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0, englishDescription: "x");
        var path = _options.MetadataPathFor(1, 1);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        json.Remove("englishDescription");
        json["pipelineVersion"] = 1;
        await File.WriteAllTextAsync(path, json.ToJsonString());

        var read = await _store.ReadAsync(1, 1);

        Assert.NotNull(read);
        Assert.Null(read.EnglishDescription);
        Assert.Equal(1, read.PipelineVersion);
        Assert.NotEqual(SceneImageFingerprint.PipelineVersion, read.PipelineVersion); // obsoleta per la pipeline attuale
    }

    [Fact]
    public async Task Save_WithoutProfile_RecordsNoProfileName()
    {
        WriteImage();

        var record = await _store.SaveAsync(1, 1, "Un orso", null, new ImagePrompt("a bear", "blurry"), 1001, 0);

        Assert.Null(record.ProfileName);
        Assert.Equal(
            SceneImageFingerprint.Compute("Un orso", null, SceneImageMetadataStore.SettingsFrom(_options),
                new ImagePrompt("a bear", "blurry")).Profile,
            record.ProfileHash);
    }

    [Fact]
    public async Task Save_WritesReadableCamelCaseJsonWithoutLeavingTemporaryFiles()
    {
        WriteImage();

        await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0);

        var metadataPath = _options.MetadataPathFor(1, 1);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(metadataPath))!.AsObject();

        Assert.Equal(1, json["version"]!.GetValue<int>());
        Assert.Equal(Prompt.Positive, json["positivePrompt"]!.GetValue<string>());
        Assert.NotNull(json["fingerprint"]);
        Assert.False(File.Exists(metadataPath + ".tmp"));
    }

    [Fact]
    public async Task Save_AgainOverwritesThePreviousRecord()
    {
        WriteImage();
        await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0);

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = await _store.SaveAsync(1, 1, "Un lupo", null, new ImagePrompt("a wolf", "blurry"), 1001, 1);

        var read = await _store.ReadAsync(1, 1);
        Assert.Equal(second, read);
        Assert.Equal(1, read!.Attempt);
        Assert.Equal("a wolf", read.PositivePrompt);
    }

    [Fact]
    public async Task Save_WithoutTheImage_ThrowsAndWritesNothing()
    {
        var ex = await Assert.ThrowsAsync<ImageGenerationException>(
            () => _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0));

        Assert.Contains("non esiste", ex.Message);
        Assert.False(File.Exists(_options.MetadataPathFor(1, 1)));
    }

    // ---- Lettura ----

    [Fact]
    public async Task Read_MissingFile_ReturnsNull()
    {
        Assert.Null(await _store.ReadAsync(1, 1));
    }

    [Fact]
    public async Task Read_CorruptJson_ReturnsNull()
    {
        WriteImage();
        await File.WriteAllTextAsync(_options.MetadataPathFor(1, 1), "{ non è json");

        Assert.Null(await _store.ReadAsync(1, 1));
    }

    [Fact]
    public async Task Read_UnsupportedVersion_ReturnsNull()
    {
        WriteImage();
        await _store.SaveAsync(1, 1, "Un orso", Visual, Prompt, 1001, 0);
        var path = _options.MetadataPathFor(1, 1);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        json["version"] = 99;
        await File.WriteAllTextAsync(path, json.ToJsonString());

        Assert.Null(await _store.ReadAsync(1, 1));
    }

    [Fact]
    public async Task Read_IncompleteRecord_ReturnsNull()
    {
        WriteImage();
        await File.WriteAllTextAsync(_options.MetadataPathFor(1, 1), """{ "version": 1, "fingerprint": "x" }""");

        Assert.Null(await _store.ReadAsync(1, 1));
    }

    // ---- Opzioni ----

    [Fact]
    public void SettingsFrom_CopiesTheTechnicalSettings()
    {
        _options.StylePromptSuffix = "suffisso";
        _options.NegativePrompt = "neg";

        var settings = SceneImageMetadataStore.SettingsFrom(_options);

        Assert.Equal(new ImageGenerationSettings(832, 1472, "suffisso", "neg"), settings);
    }

    [Fact]
    public void DefaultNegativePrompt_IsNeutralAndHasNoStyleBias()
    {
        var negative = new ComfyUiOptions().NegativePrompt;

        foreach (var biased in new[] { "photorealistic", "horror", "scary", "dark atmosphere" })
        {
            Assert.DoesNotContain(biased, negative, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("blurry", negative);
    }
}
