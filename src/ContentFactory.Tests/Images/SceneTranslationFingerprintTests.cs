using ContentFactory.Core.Images;

namespace ContentFactory.Tests.Images;

public class SceneTranslationFingerprintTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<SceneDescriptionInput> Scenes(params string[] descriptions)
        => descriptions.Select((d, i) => new SceneDescriptionInput(i + 1, d)).ToList();

    private static SceneTranslationFile FileFor(
        IReadOnlyList<SceneDescriptionInput> scenes, int scriptId = 1,
        int? version = null, int? promptVersion = null, string? fingerprint = null)
        => new(
            version ?? SceneTranslationFile.CurrentVersion,
            promptVersion ?? SceneDescriptionTranslationPrompt.Version,
            scriptId,
            fingerprint ?? SceneTranslationFingerprint.Compute(scenes),
            Now,
            new[]
            {
                new CharacterDescription("Pino", "small pigeon, pearl-grey feathers"),
                new CharacterDescription("Briciola", "cream rabbit, blue bow")
            },
            scenes.Select(s => new SceneTranslationEntry(
                s.Order, SceneTranslationFingerprint.DescriptionHash(s.Description),
                new[] { "Pino" }, $"English {s.Order}", string.Empty, string.Empty)).ToList());

    // ---- Impronta ----

    [Fact]
    public void Compute_SameDescriptions_GiveTheSameFingerprint()
    {
        Assert.Equal(
            SceneTranslationFingerprint.Compute(Scenes("uno", "due")),
            SceneTranslationFingerprint.Compute(Scenes("uno", "due")));
    }

    [Fact]
    public void Compute_ChangingOneDescription_ChangesTheFingerprint()
    {
        Assert.NotEqual(
            SceneTranslationFingerprint.Compute(Scenes("uno", "due")),
            SceneTranslationFingerprint.Compute(Scenes("uno", "tre")));
    }

    [Fact]
    public void Compute_SceneCountAndOrderMatter()
    {
        Assert.NotEqual(
            SceneTranslationFingerprint.Compute(Scenes("uno", "due")),
            SceneTranslationFingerprint.Compute(Scenes("uno", "due", "tre")));
        Assert.NotEqual(
            SceneTranslationFingerprint.Compute(Scenes("uno", "due")),
            SceneTranslationFingerprint.Compute(Scenes("due", "uno")));
    }

    [Fact]
    public void Compute_SurroundingSpacesAndLineEndings_DoNotChangeIt()
    {
        Assert.Equal(
            SceneTranslationFingerprint.Compute(Scenes("riga uno\r\nriga due", "due")),
            SceneTranslationFingerprint.Compute(Scenes("  riga uno\nriga due  ", "due  ")));
    }

    [Fact]
    public void Compute_IsLowercaseSha256Hex()
    {
        Assert.Matches("^[0-9a-f]{64}$", SceneTranslationFingerprint.Compute(Scenes("uno")));
        Assert.Matches("^[0-9a-f]{64}$", SceneTranslationFingerprint.DescriptionHash("uno"));
    }

    // ---- Riutilizzo ----

    [Fact]
    public void IsReusable_FileMatchingTheCurrentDescriptions_IsReused()
    {
        var scenes = Scenes("uno", "due", "tre");

        Assert.True(SceneTranslationFingerprint.IsReusable(FileFor(scenes), 1, scenes));
    }

    [Fact]
    public void IsReusable_MissingFile_IsNotReused()
    {
        Assert.False(SceneTranslationFingerprint.IsReusable(null, 1, Scenes("uno")));
    }

    [Fact]
    public void IsReusable_ChangedOriginalDescription_IsNotReused()
    {
        var file = FileFor(Scenes("uno", "due", "tre"));

        Assert.False(SceneTranslationFingerprint.IsReusable(file, 1, Scenes("uno", "DUE MODIFICATA", "tre")));
    }

    [Fact]
    public void IsReusable_AddedOrRemovedScene_IsNotReused()
    {
        var file = FileFor(Scenes("uno", "due"));

        Assert.False(SceneTranslationFingerprint.IsReusable(file, 1, Scenes("uno", "due", "tre")));
        Assert.False(SceneTranslationFingerprint.IsReusable(file, 1, Scenes("uno")));
    }

    [Fact]
    public void IsReusable_OtherScript_IsNotReused()
    {
        var scenes = Scenes("uno");

        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, scriptId: 2), 1, scenes));
    }

    [Fact]
    public void IsReusable_FormerFormatOrPromptVersion_IsNotReused()
    {
        var scenes = Scenes("uno");

        // Il formato 1 e le istruzioni 1 (una didascalia per scena) non sono riutilizzabili con lo schema v2.
        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, version: 1), 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, promptVersion: 1), 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, version: 99), 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, promptVersion: 99), 1, scenes));
    }

    [Fact]
    public void IsReusable_WrongFingerprint_IsNotReused()
    {
        var scenes = Scenes("uno");

        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, fingerprint: "altra"), 1, scenes));
    }

    [Fact]
    public void IsReusable_EmptyDescriptionOrAlteredSourceHash_IsNotReused()
    {
        var scenes = Scenes("uno", "due");
        var file = FileFor(scenes);

        var emptyDescription = file with
        {
            Scenes = new[] { file.Scenes[0], file.Scenes[1] with { Description = "  " } }
        };
        var wrongHash = file with
        {
            Scenes = new[] { file.Scenes[0], file.Scenes[1] with { SourceHash = "xxx" } }
        };

        Assert.False(SceneTranslationFingerprint.IsReusable(emptyDescription, 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(wrongHash, 1, scenes));
    }

    [Fact]
    public void IsReusable_SceneCitingACharacterMissingFromTheCatalog_IsNotReused()
    {
        var scenes = Scenes("uno", "due");
        var file = FileFor(scenes);
        var tampered = file with
        {
            Scenes = new[] { file.Scenes[0], file.Scenes[1] with { Characters = new[] { "Fantasma" } } }
        };

        Assert.False(SceneTranslationFingerprint.IsReusable(tampered, 1, scenes));
    }

    [Fact]
    public void IsReusable_SceneWithoutCharacters_IsFine()
    {
        var scenes = Scenes("uno");
        var file = FileFor(scenes);
        var noCharacters = file with { Scenes = new[] { file.Scenes[0] with { Characters = Array.Empty<string>() } } };

        Assert.True(SceneTranslationFingerprint.IsReusable(noCharacters, 1, scenes));
    }

    // ---- File: accesso e soggetto provvisorio ----

    [Fact]
    public void SceneFor_ReturnsTheEntryOfAScene()
    {
        var file = FileFor(Scenes("uno", "due"));

        Assert.Equal("English 2", file.SceneFor(2)!.Description);
        Assert.Null(file.SceneFor(9));
    }

    [Fact]
    public void CharacterDescriptionFor_IgnoresCase()
    {
        var file = FileFor(Scenes("uno"));

        Assert.Equal("cream rabbit, blue bow", file.CharacterDescriptionFor("BRICIOLA"));
        Assert.Null(file.CharacterDescriptionFor("Fantasma"));
    }

    [Fact]
    public void ImageContentFor_ReturnsOnlyTheCharactersOfTheSceneInTheOrderOfTheScene()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[]
            {
                new SceneTranslationEntry(
                    1, "h", new[] { "Briciola", "Pino" }, "the rabbit and the pigeon talk in a garden.",
                    "completely gray garden", "dim evening light.")
            }
        };

        var content = file.ImageContentFor(1)!;

        Assert.Equal(new[] { "Briciola", "Pino" }, content.Characters.Select(c => c.Name).ToArray());
        Assert.Equal("cream rabbit, blue bow", content.Characters[0].Description);
        Assert.Equal("small pigeon, pearl-grey feathers", content.Characters[1].Description);
        Assert.Equal("the rabbit and the pigeon talk in a garden.", content.Description);
        Assert.Equal("completely gray garden", content.Colors);
        Assert.Equal("dim evening light.", content.Lighting);
    }

    [Fact]
    public void ImageContentFor_CharactersNotInTheScene_AreExcludedEvenIfInTheCatalog()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[]
            {
                new SceneTranslationEntry(1, "h", new[] { "Briciola" }, "the rabbit waves", "", "")
            }
        };

        var content = file.ImageContentFor(1)!;
        var prompt = ImagePromptBuilder.Build(content, null, null, null);

        Assert.Equal("Briciola", Assert.Single(content.Characters).Name);
        Assert.DoesNotContain("pigeon", prompt.Positive); // Pino è nel catalogo ma non nella scena
        Assert.Contains("cream rabbit, blue bow", prompt.Positive);
    }

    [Fact]
    public void ImageContentFor_SceneWithoutCharacters_HasNoCharacters()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[]
            {
                new SceneTranslationEntry(1, "h", Array.Empty<string>(), "an empty meadow at noon.", "", "")
            }
        };

        Assert.Empty(file.ImageContentFor(1)!.Characters);
    }

    [Fact]
    public void ImageContentFor_CopiesTheCanonicalDescriptionVerbatimInEverySceneWhereTheCharacterAppears()
    {
        var file = FileFor(Scenes("uno", "due", "tre"));

        foreach (var order in new[] { 1, 2, 3 })
        {
            Assert.Equal("small pigeon, pearl-grey feathers", Assert.Single(file.ImageContentFor(order)!.Characters).Description);
        }
    }

    [Fact]
    public void ImageContentFor_UnknownScene_ReturnsNull()
    {
        Assert.Null(FileFor(Scenes("uno")).ImageContentFor(9));
    }
}
