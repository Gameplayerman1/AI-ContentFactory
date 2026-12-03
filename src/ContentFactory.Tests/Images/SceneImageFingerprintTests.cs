using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;

namespace ContentFactory.Tests.Images;

public class SceneImageFingerprintTests
{
    private static readonly ImageGenerationSettings Settings = new(832, 1472, "suffix", "blurry, text");
    private static readonly ImagePrompt Prompt = new("positive", "negative");

    private static VisualSnapshot Snapshot(
        string name = "Profilo", string style = "watercolor", string technique = "brush",
        string palette = "pastel", string lighting = "warm", string negative = "")
        => new(name, style, technique, palette, lighting, negative);

    private static SceneImageHashes Compute(
        string description = "Un orso", VisualSnapshot? visual = null, ImageGenerationSettings? settings = null,
        ImagePrompt? prompt = null)
        => SceneImageFingerprint.Compute(description, visual, settings ?? Settings, prompt ?? Prompt);

    [Fact]
    public void Compute_SameInputs_GiveSameHashes()
    {
        Assert.Equal(Compute(visual: Snapshot()), Compute(visual: Snapshot()));
    }

    [Fact]
    public void Compute_ProducesLowercaseSha256Hex()
    {
        var hashes = Compute(visual: Snapshot());

        foreach (var hash in new[] { hashes.Fingerprint, hashes.Description, hashes.Profile, hashes.Settings, hashes.Prompt })
        {
            Assert.Equal(64, hash.Length);
            Assert.Matches("^[0-9a-f]{64}$", hash);
        }
    }

    [Fact]
    public void Compute_DifferentDescription_ChangesFingerprintAndDescriptionOnly()
    {
        var a = Compute("Un orso", Snapshot());
        var b = Compute("Un lupo", Snapshot());

        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
        Assert.NotEqual(a.Description, b.Description);
        Assert.Equal(a.Profile, b.Profile);
        Assert.Equal(a.Settings, b.Settings);
    }

    [Fact]
    public void Compute_SurroundingSpacesAndLineEndings_DoNotMakeTheImageObsolete()
    {
        var a = Compute("Riga uno\r\nriga due");
        var b = Compute("  Riga uno\nriga due  \n");

        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("style")]
    [InlineData("technique")]
    [InlineData("palette")]
    [InlineData("lighting")]
    [InlineData("negative")]
    public void Compute_AnyProfileSettingChange_ChangesFingerprintAndProfileOnly(string field)
    {
        var original = Snapshot(negative: "dark");
        var changed = field switch
        {
            "style" => Snapshot(style: "pixel art", negative: "dark"),
            "technique" => Snapshot(technique: "pencil", negative: "dark"),
            "palette" => Snapshot(palette: "neon", negative: "dark"),
            "lighting" => Snapshot(lighting: "cold", negative: "dark"),
            _ => Snapshot(negative: "dark, text")
        };

        var a = Compute(visual: original);
        var b = Compute(visual: changed);

        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
        Assert.NotEqual(a.Profile, b.Profile);
        Assert.Equal(a.Description, b.Description);
    }

    [Fact]
    public void Compute_ProfileNameChange_DoesNotMakeTheImageObsolete()
    {
        Assert.Equal(
            Compute(visual: Snapshot(name: "Primo nome")).Fingerprint,
            Compute(visual: Snapshot(name: "Secondo nome")).Fingerprint);
    }

    [Fact]
    public void Compute_NoProfileDiffersFromAProfile()
    {
        Assert.NotEqual(Compute(visual: null).Fingerprint, Compute(visual: Snapshot()).Fingerprint);
        Assert.NotEqual(Compute(visual: null).Profile, Compute(visual: Snapshot()).Profile);
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("suffix")]
    public void Compute_TechnicalSettingChange_ChangesFingerprintAndSettingsOnly(string setting)
    {
        var changed = setting switch
        {
            "width" => Settings with { Width = 768 },
            "height" => Settings with { Height = 1344 },
            _ => Settings with { StyleSuffix = "altro suffisso" }
        };

        var a = Compute(settings: Settings);
        var b = Compute(settings: changed);

        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
        Assert.NotEqual(a.Settings, b.Settings);
        Assert.Equal(a.Profile, b.Profile);
    }

    [Fact]
    public void Compute_DefaultNegative_MattersOnlyWhenTheProfileHasNoOwnNegative()
    {
        var other = Settings with { DefaultNegativePrompt = "un altro negativo" };

        // Senza negative nel profilo il predefinito è quello effettivo: cambiarlo cambia l'immagine.
        Assert.NotEqual(
            Compute(visual: Snapshot(negative: ""), settings: Settings).Fingerprint,
            Compute(visual: Snapshot(negative: ""), settings: other).Fingerprint);
        Assert.NotEqual(Compute(visual: null, settings: Settings).Fingerprint, Compute(visual: null, settings: other).Fingerprint);

        // Con un negative nel profilo il predefinito non viene usato: non deve rendere obsolete le immagini.
        Assert.Equal(
            Compute(visual: Snapshot(negative: "dark"), settings: Settings).Fingerprint,
            Compute(visual: Snapshot(negative: "dark"), settings: other).Fingerprint);
    }

    [Fact]
    public void Compute_FinalPrompt_IsRecordedButDoesNotChangeTheFingerprint()
    {
        var a = Compute(prompt: new ImagePrompt("positivo A", "negativo"));
        var b = Compute(prompt: new ImagePrompt("positivo B", "negativo"));

        Assert.Equal(a.Fingerprint, b.Fingerprint);
        Assert.NotEqual(a.Prompt, b.Prompt);
    }

    [Fact]
    public void Compute_PartsAreSeparatedUnambiguously()
    {
        var a = Compute(visual: Snapshot(style: "ab", technique: "c"));
        var b = Compute(visual: Snapshot(style: "a", technique: "bc"));

        Assert.NotEqual(a.Profile, b.Profile);
        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
    }

    [Fact]
    public void Compute_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => SceneImageFingerprint.Compute("x", null, null!, Prompt));
        Assert.Throws<ArgumentNullException>(() => SceneImageFingerprint.Compute("x", null, Settings, null!));
    }

    [Fact]
    public void PipelineVersion_IsPartOfTheContract()
    {
        // 5: schema di traduzione v4 con catalogo a ID, gruppi, oggetti, interazioni ed evidenze (1 = descrizione
        // originale, 2 = descrizione inglese unica, 3 = campi strutturati con personaggi, 4 = soggetti generici).
        Assert.Equal(5, SceneImageFingerprint.PipelineVersion);
        Assert.Equal(1, SceneImageRecord.CurrentVersion);
    }
}
