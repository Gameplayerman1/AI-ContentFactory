using ContentFactory.Core.Images;

namespace ContentFactory.Tests.Images;

public class SceneTranslationFingerprintTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static readonly SubjectDescription Pino = new(
        "s1", "Pino", "pigeon", new[] { "peach beak", "pearl-grey feathers", "lilac chest", "amber eyes" });

    private static readonly SubjectDescription Briciola = new(
        "s2", "Briciola", "rabbit", new[] { "long upright ears", "cream coat", "blue bow" });

    private static IReadOnlyList<SceneDescriptionInput> Scenes(params string[] descriptions)
        => descriptions.Select((d, i) => new SceneDescriptionInput(i + 1, d)).ToList();

    private static SceneTranslationEntry Entry(
        int order, string hash, string environment = "", IReadOnlyList<SceneSubjectEntry>? subjects = null,
        IReadOnlyList<SceneGroup>? groups = null, IReadOnlyList<SceneObject>? objects = null,
        IReadOnlyList<SceneInteraction>? interactions = null, string framing = "", string palette = "",
        string lighting = "", IReadOnlyList<string>? avoid = null)
        => new(
            order, hash, framing, subjects ?? Array.Empty<SceneSubjectEntry>(), groups ?? Array.Empty<SceneGroup>(),
            objects ?? Array.Empty<SceneObject>(), interactions ?? Array.Empty<SceneInteraction>(), environment,
            palette, lighting, avoid ?? Array.Empty<string>());

    private static SceneTranslationFile FileFor(
        IReadOnlyList<SceneDescriptionInput> scenes, int scriptId = 1,
        int? version = null, int? promptVersion = null, string? fingerprint = null)
        => new(
            version ?? SceneTranslationFile.CurrentVersion,
            promptVersion ?? SceneDescriptionTranslationPrompt.Version,
            scriptId,
            fingerprint ?? SceneTranslationFingerprint.Compute(scenes),
            Now,
            new[] { Pino, Briciola },
            scenes.Select(s => Entry(
                s.Order, SceneTranslationFingerprint.DescriptionHash(s.Description), $"English {s.Order}",
                new[] { new SceneSubjectEntry("s1", "", $"action {s.Order}") })).ToList());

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
    public void IsReusable_FormerFormatsOrPromptVersions_AreNotReused()
    {
        var scenes = Scenes("uno");

        // Le versioni 1, 2 e 3 (e qualsiasi altra) non sono riutilizzabili con lo schema v4.
        foreach (var old in new[] { 1, 2, 3, 99 })
        {
            Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, version: old), 1, scenes));
            Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, promptVersion: old), 1, scenes));
        }
    }

    [Fact]
    public void IsReusable_WrongFingerprint_IsNotReused()
    {
        var scenes = Scenes("uno");

        Assert.False(SceneTranslationFingerprint.IsReusable(FileFor(scenes, fingerprint: "altra"), 1, scenes));
    }

    [Fact]
    public void IsReusable_SceneWithNothingOrAlteredSourceHash_IsNotReused()
    {
        var scenes = Scenes("uno", "due");
        var file = FileFor(scenes);

        var empty = file with { Scenes = new[] { file.Scenes[0], Entry(2, file.Scenes[1].SourceHash) } };
        var wrongHash = file with { Scenes = new[] { file.Scenes[0], file.Scenes[1] with { SourceHash = "xxx" } } };

        Assert.False(SceneTranslationFingerprint.IsReusable(empty, 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(wrongHash, 1, scenes));
    }

    [Fact]
    public void IsReusable_SceneCitingASubjectMissingFromTheCatalog_IsNotReused()
    {
        var scenes = Scenes("uno", "due");
        var file = FileFor(scenes);
        var tampered = file with
        {
            Scenes = new[]
            {
                file.Scenes[0],
                file.Scenes[1] with { Subjects = new[] { new SceneSubjectEntry("s9", "", "x") } }
            }
        };

        Assert.False(SceneTranslationFingerprint.IsReusable(tampered, 1, scenes));
    }

    [Fact]
    public void IsReusable_InteractionCitingAnElementOutsideTheScene_IsNotReused()
    {
        var scenes = Scenes("uno");
        var file = FileFor(scenes);

        var broken = file with
        {
            Scenes = new[]
            {
                file.Scenes[0] with { Interactions = new[] { new SceneInteraction("s1", new[] { "o9" }, "{s1} takes {o9}") } }
            }
        };
        var brokenText = file with
        {
            Scenes = new[]
            {
                file.Scenes[0] with
                {
                    Objects = new[] { new SceneObject("o1", "cup", new[] { "red" }, "") },
                    Interactions = new[] { new SceneInteraction("s1", new[] { "o1" }, "{s1} takes {o2}") }
                }
            }
        };

        Assert.False(SceneTranslationFingerprint.IsReusable(broken, 1, scenes));
        Assert.False(SceneTranslationFingerprint.IsReusable(brokenText, 1, scenes));
    }

    [Fact]
    public void IsReusable_ConsistentInteraction_IsFine()
    {
        var scenes = Scenes("uno");
        var file = FileFor(scenes);
        var good = file with
        {
            Scenes = new[]
            {
                file.Scenes[0] with
                {
                    Objects = new[] { new SceneObject("o1", "cup", new[] { "red" }, "") },
                    Interactions = new[] { new SceneInteraction("s1", new[] { "o1" }, "{s1} takes {o1}") }
                }
            }
        };

        Assert.True(SceneTranslationFingerprint.IsReusable(good, 1, scenes));
    }

    [Fact]
    public void IsReusable_SceneWithOnlyEnvironment_OrOnlyAGroup_IsFine()
    {
        var scenes = Scenes("uno");
        var hash = SceneTranslationFingerprint.DescriptionHash("uno");
        var file = FileFor(scenes);

        var environmentOnly = file with { Scenes = new[] { Entry(1, hash, "an empty meadow") } };
        var groupOnly = file with
        {
            Scenes = new[] { Entry(1, hash, groups: new[] { new SceneGroup("g1", "people", "a crowd", Array.Empty<string>(), "", "") }) }
        };

        Assert.True(SceneTranslationFingerprint.IsReusable(environmentOnly, 1, scenes));
        Assert.True(SceneTranslationFingerprint.IsReusable(groupOnly, 1, scenes));
    }

    // ---- File: accesso e contenuto per il prompt ----

    [Fact]
    public void SceneFor_ReturnsTheEntryOfAScene()
    {
        var file = FileFor(Scenes("uno", "due"));

        Assert.Equal("English 2", file.SceneFor(2)!.Environment);
        Assert.Null(file.SceneFor(9));
    }

    [Fact]
    public void SubjectFor_FindsByIdIgnoringCase()
    {
        var file = FileFor(Scenes("uno"));

        Assert.Equal("rabbit", file.SubjectFor("S2")!.Ref);
        Assert.Null(file.SubjectFor("s9"));
    }

    [Fact]
    public void ImageContentFor_ResolvesSubjectsGroupsObjectsAndRendersInteractionsOnceWithRefs()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[]
            {
                Entry(1, "h", "a garden",
                    new[] { new SceneSubjectEntry("s2", "on the left", "sitting"), new SceneSubjectEntry("s1", "on the right", "standing") },
                    new[] { new SceneGroup("g1", "people", "a crowd", new[] { "red hats" }, "behind", "cheering") },
                    new[] { new SceneObject("o1", "flower", new[] { "gray petals" }, "between them") },
                    new[] { new SceneInteraction("s2", new[] { "s1", "o1" }, "{s2} offers {o1} to {s1}") },
                    "two subjects side by side", "gray tones", "dim evening light", new[] { "text" })
            }
        };

        var content = file.ImageContentFor(1)!;

        Assert.Equal(new[] { "s2", "s1" }, content.Subjects.Select(s => s.Id).ToArray());
        Assert.Equal("rabbit", content.Subjects[0].Ref);
        Assert.Equal(Briciola.Traits, content.Subjects[0].Traits);
        Assert.Equal("sitting", content.Subjects[0].Action);
        Assert.Equal("on the left", content.Subjects[0].Position);
        var group = Assert.Single(content.Groups);
        Assert.Equal(("people", "a crowd", "cheering"), (group.Ref, group.Count, group.Action));
        var obj = Assert.Single(content.Objects);
        Assert.Equal(("flower", "between them"), (obj.Ref, obj.Position));
        Assert.Equal("rabbit offers flower to pigeon", Assert.Single(content.Interactions)); // nessuna descrizione fisica ripetuta
        Assert.Equal("a garden", content.Environment);
        Assert.Equal("two subjects side by side", content.Framing);
        Assert.Equal("gray tones", content.Palette);
        Assert.Equal("dim evening light", content.Lighting);
        Assert.Equal(new[] { "text" }, content.Avoid);
    }

    [Fact]
    public void ImageContentFor_SubjectsNotInTheScene_AreExcludedEvenIfInTheCatalog()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[] { Entry(1, "h", "a field", new[] { new SceneSubjectEntry("s2", "", "waves") }) }
        };

        var content = file.ImageContentFor(1)!;
        var prompt = ImagePromptBuilder.Build(content, null, null, null);

        Assert.Equal("s2", Assert.Single(content.Subjects).Id);
        Assert.DoesNotContain("pigeon", prompt.Positive); // Pino è nel catalogo ma non nella scena
        Assert.Contains("rabbit, long upright ears, cream coat, blue bow", prompt.Positive);
    }

    [Fact]
    public void ImageContentFor_SceneWithoutSubjects_HasNoSubjects()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[] { Entry(1, "h", "an empty meadow at noon") }
        };

        var content = file.ImageContentFor(1)!;

        Assert.Empty(content.Subjects);
        Assert.Empty(content.Interactions);
    }

    [Fact]
    public void ImageContentFor_CopiesTheCatalogTraitsVerbatimInEverySceneWhereTheSubjectAppears()
    {
        var file = FileFor(Scenes("uno", "due", "tre"));

        foreach (var order in new[] { 1, 2, 3 })
        {
            var subject = Assert.Single(file.ImageContentFor(order)!.Subjects);
            Assert.Equal(Pino.Traits, subject.Traits);
        }
    }

    [Fact]
    public void ImageContentFor_InteractionWithAnUnresolvablePlaceholder_IsSkippedNotRenderedHalfway()
    {
        var file = FileFor(Scenes("uno")) with
        {
            Scenes = new[]
            {
                Entry(1, "h", "a field", new[] { new SceneSubjectEntry("s1", "", "") },
                    interactions: new[] { new SceneInteraction("s1", new[] { "s2" }, "{s1} greets {s2}") })
            }
        };

        Assert.Empty(file.ImageContentFor(1)!.Interactions);
    }

    [Fact]
    public void ImageContentFor_UnknownScene_ReturnsNull()
    {
        Assert.Null(FileFor(Scenes("uno")).ImageContentFor(9));
    }
}
