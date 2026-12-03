using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;

namespace ContentFactory.Tests.Images;

public class ImagePromptBuilderTests
{
    private static readonly string[] PigeonTraits = { "peach beak", "pearl-grey feathers", "lilac chest", "amber eyes" };
    private static readonly string[] RabbitTraits = { "long upright ears", "cream fluffy coat", "blue bow near one ear", "brown eyes" };
    private static readonly string[] GreenTraits = { "yellow beak", "emerald feathers", "black eyes", "tiny feet" };

    private const string PigeonFull = "pigeon, peach beak, pearl-grey feathers, lilac chest, amber eyes";
    private const string PigeonShort = "pigeon, peach beak, pearl-grey feathers, lilac chest";
    private const string RabbitFull = "rabbit, long upright ears, cream fluffy coat, blue bow near one ear, brown eyes";
    private const string RabbitShort = "rabbit, long upright ears, cream fluffy coat, blue bow near one ear";
    private const string GreenShort = "green bird, yellow beak, emerald feathers, black eyes";

    private static PromptEntity Pino(string action = "", string position = "")
        => new("s1", "pigeon", PigeonTraits, position, action);

    private static PromptEntity Briciola(string action = "", string position = "")
        => new("s2", "rabbit", RabbitTraits, position, action);

    private static PromptEntity Verde(string action = "", string position = "")
        => new("s3", "green bird", GreenTraits, position, action);

    private static VisualSnapshot Profile(
        string style = "3D animated film style", string technique = "soft PBR rendering",
        string palette = "pastel colors, sage green, blush pink", string lighting = "warm natural light",
        string negative = "")
        => new("Profilo", style, technique, palette, lighting, negative);

    private static ImageSceneContent Scene(
        string environment = "a forest", PromptEntity[]? subjects = null, string framing = "",
        string palette = "", string lighting = "", string[]? avoid = null,
        PromptEntity[]? groups = null, PromptEntity[]? objects = null, string[]? interactions = null)
        => new(
            framing, subjects ?? Array.Empty<PromptEntity>(), groups ?? Array.Empty<PromptEntity>(),
            objects ?? Array.Empty<PromptEntity>(), interactions ?? Array.Empty<string>(), environment, palette,
            lighting, avoid ?? Array.Empty<string>());

    // ---- Soggetti: aspetto, posizione e azione nella stessa unità ----

    [Fact]
    public void Build_SceneWithOneSubject_PutsTheFullFormAndTheActionTogetherFirst()
    {
        var prompt = ImagePromptBuilder.Build(Scene("over a forest", new[] { Pino("flying") }), null, null, null);

        Assert.Equal($"{PigeonFull}, flying, over a forest", prompt.Positive);
        Assert.StartsWith(PigeonFull, prompt.Positive, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_PositionComesBeforeTheAction()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a forest", new[] { Pino("flying", "on the left") }), null, null, null);

        Assert.Equal($"{PigeonFull}, on the left, flying, a forest", prompt.Positive);
    }

    [Fact]
    public void Build_SubjectWithoutAction_UsesOnlyItsForm()
    {
        var prompt = ImagePromptBuilder.Build(Scene("over a forest", new[] { Pino() }), null, null, null);

        Assert.Equal($"{PigeonFull}, over a forest", prompt.Positive);
    }

    [Fact]
    public void Build_SceneWithTwoSubjects_KeepsBothFullFormsEachBoundToItsOwnAction()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", new[] { Pino("standing on the left"), Briciola("sitting on the right") }),
            null, null, null);

        Assert.Equal(
            $"{PigeonFull}, standing on the left. {RabbitFull}, sitting on the right, in a garden", prompt.Positive);
    }

    [Fact]
    public void Build_SceneWithThreeSubjects_UsesTheShortFormsRefPlusFirstThreeTraits()
    {
        Assert.Equal(3, ImagePromptBuilder.CrowdedSceneThreshold);

        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", new[] { Pino("on the left"), Briciola("in the middle"), Verde("on the right") }),
            null, null, null);

        Assert.Equal(
            $"{PigeonShort}, on the left. {RabbitShort}, in the middle. {GreenShort}, on the right, in a garden",
            prompt.Positive);
        Assert.DoesNotContain("amber eyes", prompt.Positive);
        Assert.DoesNotContain("brown eyes", prompt.Positive);
    }

    [Fact]
    public void Build_ShortFormsAreUsedOnlyFromThreeSubjectsOrGroups()
    {
        var two = ImagePromptBuilder.Build(Scene("x", new[] { Pino(), Briciola() }), null, null, null);
        var three = ImagePromptBuilder.Build(Scene("x", new[] { Pino(), Briciola(), Verde() }), null, null, null);

        Assert.Contains("amber eyes", two.Positive);
        Assert.DoesNotContain("amber eyes", three.Positive);
    }

    [Fact]
    public void Build_GroupsCountTowardsTheCrowdedThreshold()
    {
        var group = new PromptEntity("g1", "ducklings", new[] { "yellow fluff", "orange bills", "tiny size", "wet feet" }, "behind", "following", "five");

        var prompt = ImagePromptBuilder.Build(
            Scene("a pond", new[] { Pino(), Briciola() }, groups: new[] { group }), null, null, null);

        Assert.DoesNotContain("amber eyes", prompt.Positive);
        Assert.Contains("five ducklings, yellow fluff, orange bills, tiny size, behind, following", prompt.Positive);
        Assert.DoesNotContain("wet feet", prompt.Positive);
    }

    [Fact]
    public void Build_SceneOverTheTokenBudget_SwitchesToShortFormsEvenWithTwoSubjects()
    {
        var traits1 = Enumerable.Range(1, 20).Select(i => $"feature{i}").ToArray();
        var traits2 = Enumerable.Range(1, 20).Select(i => $"detail{i}").ToArray();
        var subjects = new[]
        {
            new PromptEntity("a", "kindone", traits1, Action: "left"),
            new PromptEntity("b", "kindtwo", traits2, Action: "right")
        };

        var prompt = ImagePromptBuilder.Build(Scene("x", subjects), null, null, null);

        Assert.Equal(
            "kindone, feature1, feature2, feature3, left. kindtwo, detail1, detail2, detail3, right, x", prompt.SceneText);
    }

    [Fact]
    public void Build_NeverTruncatesOrDropsContentToFitTheBudget()
    {
        var environment = string.Join(", ", Enumerable.Range(1, 40).Select(i => $"object{i}"));
        var prompt = ImagePromptBuilder.Build(
            Scene(environment, new[] { Pino("flying") }, framing: "wide shot", palette: "red roof, blue door",
                lighting: "dim light"),
            Profile(), null, null);

        Assert.True(prompt.EstimatedSceneTokens > ImagePromptBuilder.SceneTokenBudget);
        Assert.Contains(environment, prompt.Positive);
        Assert.Contains(PigeonShort, prompt.Positive);
        Assert.Contains("flying", prompt.Positive);
        Assert.Contains("wide shot", prompt.Positive);
        Assert.Contains("red roof, blue door", prompt.Positive);
        Assert.Contains("dim light", prompt.Positive);
        Assert.Contains("3D animated film style", prompt.Positive);
    }

    [Fact]
    public void Build_SameSubjectIdListedTwice_AppearsOnce()
    {
        var again = new PromptEntity("S1", "pigeon", PigeonTraits, Action: "b");

        var prompt = ImagePromptBuilder.Build(Scene("x", new[] { Pino("a"), again }), null, null, null);

        Assert.Equal(1, CountOf(prompt.Positive, "pearl-grey feathers"));
        Assert.Contains(", a,", prompt.Positive);
        Assert.DoesNotContain(", b", prompt.Positive);
    }

    [Fact]
    public void Build_FormsAreNeverMixedAcrossSubjects()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x", new[] { Pino("left"), Briciola("right") }), null, null, null);

        var blocks = prompt.SceneText!.Split(". ");

        Assert.DoesNotContain("rabbit", blocks[0]);
        Assert.DoesNotContain("pigeon", blocks[1]);
    }

    [Fact]
    public void Build_SceneWithoutSubjects_HasNoSubjectBlock()
    {
        var prompt = ImagePromptBuilder.Build(Scene("an empty meadow at noon"), null, null, null);

        Assert.Equal("an empty meadow at noon", prompt.Positive);
    }

    [Fact]
    public void Build_IgnoresEntitiesWithoutARef()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", new[] { new PromptEntity("o", "  ", new[] { "dark" }, Action: "moves"), Pino() }), null, null, null);

        Assert.Equal($"{PigeonFull}, x", prompt.Positive);
    }

    // ---- Gruppi, oggetti, interazioni ----

    [Fact]
    public void Build_GroupWithoutIndividualIdentification_IsOneUnitWithCountAndCommonTraits()
    {
        var crowd = new PromptEntity("g1", "pedestrians", new[] { "dark coats" }, "along the street", "walking", "many");

        var prompt = ImagePromptBuilder.Build(Scene("a city street", groups: new[] { crowd }), null, null, null);

        Assert.Equal("many pedestrians, dark coats, along the street, walking, a city street", prompt.Positive);
    }

    [Fact]
    public void Build_Group_IsNotMovedIntoTheEnvironmentOrObjects()
    {
        var flock = new PromptEntity("g1", "sheep", new[] { "white wool" }, Count: "twenty");

        var prompt = ImagePromptBuilder.Build(Scene("a hill", new[] { Pino("flying") }, groups: new[] { flock }), null, null, null);

        Assert.Equal($"{PigeonFull}, flying. twenty sheep, white wool, a hill", prompt.Positive);
    }

    [Fact]
    public void Build_ObjectsKeepAllTheirTraitsEvenInCrowdedScenes()
    {
        var kite = new PromptEntity("o1", "kite", new[] { "red fabric", "long tail", "wooden frame", "white string", "gold stars" });

        var prompt = ImagePromptBuilder.Build(
            Scene("a field", new[] { Pino(), Briciola(), Verde() }, objects: new[] { kite }), null, null, null);

        Assert.Contains("kite, red fabric, long tail, wooden frame, white string, gold stars", prompt.Positive);
    }

    [Fact]
    public void Build_ObjectComesAfterTheSubjectsAndInteractions_BeforeTheEnvironment()
    {
        var kite = new PromptEntity("o1", "kite", new[] { "red fabric" }, "in the sky");

        var prompt = ImagePromptBuilder.Build(
            Scene("a field", new[] { Pino("looking up") }, objects: new[] { kite }), null, null, null);

        Assert.Equal($"{PigeonFull}, looking up, kite, red fabric, in the sky, a field", prompt.Positive);
    }

    [Fact]
    public void Build_InteractionIsWrittenOnceAfterTheUnits()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("on the left"), Briciola("on the right") },
                interactions: new[] { "pigeon hands a flower to rabbit", "Pigeon hands a flower to rabbit" }),
            null, null, null);

        Assert.Equal(1, CountOf(prompt.Positive, "hands a flower"));
        Assert.Equal(
            $"{PigeonFull}, on the left. {RabbitFull}, on the right, pigeon hands a flower to rabbit, a garden",
            prompt.Positive);
    }

    // ---- Composizione, colori, luce ----

    [Fact]
    public void Build_FramingComesFirst()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", new[] { Pino("on the left"), Briciola("on the right") }, framing: "two subjects side by side"),
            null, null, null);

        Assert.StartsWith("two subjects side by side, " + PigeonFull, prompt.Positive, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ScenePaletteAndLighting_FollowTheEnvironmentInThatOrder()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("standing") }, palette: "gray flowers, red gate", lighting: "dim evening light"),
            null, null, null);

        Assert.Equal($"{PigeonFull}, standing, a garden, gray flowers, red gate, dim evening light", prompt.Positive);
    }

    [Fact]
    public void Build_ColorsInsideTraits_StayBoundToTheirEntity()
    {
        var prompt = ImagePromptBuilder.Build(Scene("a garden", new[] { Pino("standing") }), null, null, null);

        Assert.Contains("pearl-grey feathers", prompt.Positive);
        Assert.Contains("peach beak", prompt.Positive);
        Assert.DoesNotContain("pearl-grey feathers, peach beak", prompt.Positive);
    }

    [Fact]
    public void Build_EmptyPaletteAndLighting_AreNotAdded()
    {
        var prompt = ImagePromptBuilder.Build(Scene("a garden", new[] { Pino("standing") }, palette: "  "), null, null, null);

        Assert.Equal($"{PigeonFull}, standing, a garden", prompt.Positive);
    }

    // ---- Profilo ----

    [Fact]
    public void Build_ScenePalette_TakesPriorityOverTheProfilePalette()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden", palette: "gray flowers"), Profile(), null, null);

        Assert.Contains("gray flowers", prompt.Positive);
        Assert.DoesNotContain("pastel colors", prompt.Positive);
    }

    [Fact]
    public void Build_SceneLighting_TakesPriorityOverTheProfileLighting()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden", lighting: "dim evening light"), Profile(), null, null);

        Assert.Contains("dim evening light", prompt.Positive);
        Assert.DoesNotContain("warm natural light", prompt.Positive);
    }

    [Fact]
    public void Build_EmptyScenePaletteAndLighting_FallBackToTheProfile()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden"), Profile(), null, null);

        Assert.Equal(
            "in a garden, pastel colors, sage green, blush pink, warm natural light, " +
            "3D animated film style, soft PBR rendering",
            prompt.Positive);
    }

    [Fact]
    public void Build_LightingNotStatedAnywhere_IsNeverInvented()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("standing") }), Profile(lighting: ""), null, null);

        Assert.DoesNotContain("light", prompt.Positive, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_PaletteAndLightingFallBackIndependently()
    {
        var a = ImagePromptBuilder.Build(Scene("in a garden", palette: "gray flowers"), Profile(), null, null);
        Assert.DoesNotContain("pastel colors", a.Positive);
        Assert.Contains("warm natural light", a.Positive);

        var b = ImagePromptBuilder.Build(Scene("in a garden", lighting: "dim light"), Profile(), null, null);
        Assert.Contains("pastel colors", b.Positive);
        Assert.DoesNotContain("warm natural light", b.Positive);
    }

    [Fact]
    public void Build_StyleAndTechnique_AreAlwaysPresent()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", new[] { Pino() }, palette: "gray flowers", lighting: "dim light"), Profile(), null, null);

        Assert.Contains("3D animated film style", prompt.Positive);
        Assert.Contains("soft PBR rendering", prompt.Positive);
    }

    [Fact]
    public void Build_BlankProfilePaletteAndLighting_AddNothing()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden"), Profile(palette: "", lighting: "  "), null, null);

        Assert.Equal("in a garden, 3D animated film style, soft PBR rendering", prompt.Positive);
    }

    [Fact]
    public void Build_WithoutProfile_UsesOnlyTheSceneAndTheSuffix()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden", palette: "gray flowers"), null, "high detail", "blurry");

        Assert.Equal("in a garden, gray flowers, high detail", prompt.Positive);
    }

    // ---- Ordine e pulizia ----

    [Fact]
    public void Build_FullOrder()
    {
        var kite = new PromptEntity("o1", "kite", new[] { "red fabric" });

        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("left"), Briciola("right") }, "two subjects", "gray flowers", "dim light",
                objects: new[] { kite }, interactions: new[] { "pigeon looks at rabbit" }),
            Profile(), "high detail", "blurry");

        Assert.Equal(
            $"two subjects, {PigeonFull}, left. {RabbitFull}, right, pigeon looks at rabbit, kite, red fabric, " +
            "a garden, gray flowers, dim light, 3D animated film style, soft PBR rendering, high detail",
            prompt.Positive);
    }

    [Fact]
    public void Build_SuffixComesLast()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x"), Profile(), "high detail", null);

        Assert.EndsWith(", high detail", prompt.Positive);
    }

    [Fact]
    public void Build_TrimsSpacesAndTrailingPunctuationOfEverySegment()
    {
        var fox = new PromptEntity("a", " red fox ", new[] { " white tail. " }, Action: " sitting. ");

        var prompt = ImagePromptBuilder.Build(
            Scene("  a garden. ", new[] { fox }, " wide shot, ", " gray flowers; ", " dim light, "),
            Profile(style: " 3D style, ", technique: "soft rendering."), " high detail. ", null);

        Assert.Equal(
            "wide shot, red fox, white tail, sitting, a garden, gray flowers, dim light, 3D style, soft rendering, high detail",
            prompt.Positive);
        Assert.DoesNotContain(",,", prompt.Positive);
        Assert.DoesNotContain(", ,", prompt.Positive);
    }

    [Fact]
    public void Build_RemovesRepeatedSegmentsIgnoringCase()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", palette: "Gray Flowers"), Profile(style: "gray flowers", technique: ""), null, null);

        Assert.Equal(1, CountOf(prompt.Positive.ToLowerInvariant(), "gray flowers"));
    }

    [Fact]
    public void Build_AddsNoWordsOfItsOwn()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("e", new[] { new PromptEntity("n", "k", new[] { "d" }, Action: "a") }, "c", "y", "z"),
            new VisualSnapshot("P", "s", "t", "", "", ""), "u", "n");

        Assert.Equal("c, k, d, a, e, y, z, s, t, u", prompt.Positive);
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var scene = Scene("x", new[] { Pino("a"), Briciola("b") }, "c", "y", "z", new[] { "text" });

        Assert.Equal(
            ImagePromptBuilder.Build(scene, Profile(), "suffix", "neg"),
            ImagePromptBuilder.Build(scene, Profile(), "suffix", "neg"));
    }

    [Fact]
    public void Build_ProfileNameIsNotPartOfThePrompt()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x"), new VisualSnapshot("Nome segreto", "style", "", "", "", ""), null, null);

        Assert.DoesNotContain("Nome segreto", prompt.Positive);
    }

    [Fact]
    public void Build_WorksWithEntitiesOfAnyKind_WithoutNicheRules()
    {
        var car = new PromptEntity("s1", "sedan", new[] { "metallic blue paint", "chrome wheels" }, "on the road", "turning");
        var tower = new PromptEntity("o1", "tower", new[] { "grey stone", "narrow windows" });

        var prompt = ImagePromptBuilder.Build(Scene("a valley", new[] { car }, objects: new[] { tower }), null, null, null);

        Assert.Equal(
            "sedan, metallic blue paint, chrome wheels, on the road, turning, tower, grey stone, narrow windows, a valley",
            prompt.Positive);
    }

    // ---- SceneText e stima dei token ----

    [Fact]
    public void Build_SceneText_ContainsEverySceneElementButNoStyle()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("standing") }, "wide shot", "gray flowers", "dim light"),
            Profile(), "high detail", null);

        Assert.Equal($"wide shot, {PigeonFull}, standing, a garden, gray flowers, dim light", prompt.SceneText);
        Assert.StartsWith(prompt.SceneText!, prompt.Positive, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_SceneText_IncludesProfileDefaultsWhenTheyAreUsed()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden"), Profile(), null, null);

        Assert.Equal("in a garden, pastel colors, sage green, blush pink, warm natural light", prompt.SceneText);
    }

    [Fact]
    public void Build_RecordsTheEstimatedTokensOfTheSceneAndOfTheWholePrompt()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("a garden", new[] { Pino("standing") }), Profile(), "high detail", null);

        Assert.Equal(PromptTokenEstimator.Estimate(prompt.SceneText), prompt.EstimatedSceneTokens);
        Assert.Equal(PromptTokenEstimator.Estimate(prompt.Positive), prompt.EstimatedTokens);
        Assert.True(prompt.EstimatedTokens > prompt.EstimatedSceneTokens);
        Assert.True(prompt.EstimatedSceneTokens > 0);
    }

    // ---- Negative prompt ----

    [Fact]
    public void Build_ProfileNegativePrompt_TakesPriorityOverTheDefault()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x"), Profile(negative: "photorealistic, dark"), null, "blurry");

        Assert.Equal("photorealistic, dark", prompt.Negative);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Build_BlankProfileNegative_FallsBackToTheDefault(string profileNegative)
    {
        var prompt = ImagePromptBuilder.Build(Scene("x"), Profile(negative: profileNegative), null, "blurry, text");

        Assert.Equal("blurry, text", prompt.Negative);
    }

    [Fact]
    public void Build_NoNegativeAnywhere_ReturnsEmptyNegative()
    {
        Assert.Equal(string.Empty, ImagePromptBuilder.Build(Scene("x"), null, null, null).Negative);
        Assert.Equal(string.Empty, ImagePromptBuilder.Build(Scene("x"), Profile(), null, "  ").Negative);
    }

    [Fact]
    public void Build_Avoid_IsAppendedToTheNegativeAndNeverToThePositive()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", avoid: new[] { "crowds", "cars" }), Profile(negative: "dark"), null, "blurry");

        Assert.Equal("dark, crowds, cars", prompt.Negative);
        Assert.DoesNotContain("crowds", prompt.Positive);
        Assert.DoesNotContain("cars", prompt.Positive);
    }

    [Fact]
    public void Build_Avoid_IsComparedWithWholeTermsNotSubstrings()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x", avoid: new[] { "car" }), null, null, "scary, blurry");

        Assert.Equal("scary, blurry, car", prompt.Negative);
    }

    [Fact]
    public void Build_Avoid_WorksWithoutAnyBaseNegative()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x", avoid: new[] { "crowds" }), null, null, null);

        Assert.Equal("crowds", prompt.Negative);
    }

    [Fact]
    public void Build_Avoid_SkipsTermsAlreadyInTheNegativeBlanksAndDuplicates_AndKeepsAtMostThree()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", avoid: new[] { "Text", " ", "crowds", "CROWDS", "cars", "rain", "fog" }),
            null, null, "blurry, text");

        Assert.Equal("blurry, text, crowds, cars", prompt.Negative);
    }

    [Fact]
    public void Build_NegativeOnlyDependsOnProfileAndAvoid_NotOnTheOtherSceneContent()
    {
        var a = ImagePromptBuilder.Build(Scene("x", new[] { Pino("a") }, "c", "gray", "dim"), Profile(), null, "blurry");
        var b = ImagePromptBuilder.Build(Scene("y"), Profile(), null, "blurry");

        Assert.Equal(a.Negative, b.Negative);
    }

    // ---- Argomenti non validi ----

    [Fact]
    public void Build_SceneWithNothingToDraw_Throws()
    {
        Assert.Throws<ArgumentException>(() => ImagePromptBuilder.Build(Scene(" "), Profile(), null, null));
        Assert.Throws<ArgumentNullException>(() => ImagePromptBuilder.Build(null!, Profile(), null, null));
    }

    [Fact]
    public void Build_SceneWithOnlyAFraming_IsValid()
    {
        var prompt = ImagePromptBuilder.Build(Scene("", framing: "close-up shot"), null, null, null);

        Assert.Equal("close-up shot", prompt.Positive);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
