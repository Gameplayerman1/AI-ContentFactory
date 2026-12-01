using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;

namespace ContentFactory.Tests.Images;

public class ImagePromptBuilderTests
{
    private const string Pigeon = "small anthropomorphic pigeon, pearl-grey feathers, lilac chest, amber eyes, peach beak";
    private const string Rabbit = "cream rabbit, fluffy coat, blue bow near one ear, brown eyes";
    private const string GreenBird = "small green bird, emerald feathers, yellow beak, black eyes";

    private static CharacterDescription Pino => new("Pino", Pigeon);
    private static CharacterDescription Briciola => new("Briciola", Rabbit);
    private static CharacterDescription Verde => new("Verde", GreenBird);

    private static VisualSnapshot Profile(
        string style = "3D animated film style", string technique = "soft PBR rendering",
        string palette = "pastel colors, sage green, blush pink", string lighting = "warm natural light",
        string negative = "")
        => new("Profilo", style, technique, palette, lighting, negative);

    private static ImageSceneContent Scene(
        string description = "flies over a forest", string colors = "", string lighting = "",
        params CharacterDescription[] characters)
        => new(characters, description, colors, lighting);

    // ---- Personaggi ----

    [Fact]
    public void Build_SceneWithOneCharacter_PutsTheCanonicalDescriptionFirstAndVerbatim()
    {
        var prompt = ImagePromptBuilder.Build(Scene("flies over a forest", "", "", Pino), null, null, null);

        Assert.Equal($"{Pigeon}, flies over a forest", prompt.Positive);
        Assert.StartsWith(Pigeon, prompt.Positive, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_SceneWithTwoCharacters_KeepsBothDescriptionsCompleteAndSeparate()
    {
        var prompt = ImagePromptBuilder.Build(Scene("they talk", characters: new[] { Pino, Briciola }), null, null, null);

        Assert.Equal($"{Pigeon}. {Rabbit}, they talk", prompt.Positive);
    }

    [Fact]
    public void Build_SceneWithThreeCharacters_UsesConciseDescriptionsKeepingSpeciesAndDistinctiveTraits()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("they meet in a garden", characters: new[] { Pino, Briciola, Verde }), null, null, null);

        Assert.Equal(
            "small anthropomorphic pigeon, pearl-grey feathers, lilac chest. " +
            "cream rabbit, fluffy coat, blue bow near one ear. " +
            "small green bird, emerald feathers, yellow beak, they meet in a garden",
            prompt.Positive);

        // La specie (primo tag) di ciascuno è presente; i tag successivi non sono stati riscritti, solo omessi.
        Assert.Contains("pigeon", prompt.Positive);
        Assert.Contains("rabbit", prompt.Positive);
        Assert.Contains("green bird", prompt.Positive);
        Assert.DoesNotContain("amber eyes", prompt.Positive);
        Assert.DoesNotContain("brown eyes", prompt.Positive);
    }

    [Fact]
    public void Build_ConciseDescriptionIsAlwaysAPrefixOfTheCanonicalOne()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", characters: new[] { Pino, Briciola, Verde }), null, null, null);

        var blocks = prompt.SceneText!.Split(". ");
        Assert.StartsWith(blocks[0], Pigeon, StringComparison.Ordinal);
        Assert.StartsWith(blocks[1], Rabbit, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ConcisenessAppliesOnlyFromThreeCharacters()
    {
        Assert.Equal(3, ImagePromptBuilder.CrowdedSceneThreshold);

        var two = ImagePromptBuilder.Build(Scene("x", characters: new[] { Pino, Briciola }), null, null, null);
        var three = ImagePromptBuilder.Build(Scene("x", characters: new[] { Pino, Briciola, Verde }), null, null, null);

        Assert.Contains("amber eyes", two.Positive);
        Assert.DoesNotContain("amber eyes", three.Positive);
    }

    [Fact]
    public void Build_ConciseDescriptionWithoutCommas_KeepsTheFirstWords()
    {
        var longSentence = "a small anthropomorphic pigeon with pearl grey feathers and a lilac chest and amber eyes";
        var characters = new[]
        {
            new CharacterDescription("A", longSentence),
            new CharacterDescription("B", "red fox"),
            new CharacterDescription("C", "blue whale")
        };

        var prompt = ImagePromptBuilder.Build(Scene("x", characters: characters), null, null, null);

        Assert.Equal(
            "a small anthropomorphic pigeon with pearl grey feathers and a lilac chest. red fox. blue whale, x",
            prompt.Positive);
    }

    [Fact]
    public void Build_DescriptionsAreNeverMixedAcrossCharacters()
    {
        var prompt = ImagePromptBuilder.Build(Scene("x", characters: new[] { Pino, Briciola }), null, null, null);

        var blocks = prompt.SceneText!.Split(". ");

        Assert.DoesNotContain("rabbit", blocks[0]);
        Assert.DoesNotContain("pigeon", blocks[1]);
    }

    [Fact]
    public void Build_SameCharacterListedTwice_AppearsOnce()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", characters: new[] { Pino, new CharacterDescription("PINO", Pigeon) }), null, null, null);

        Assert.Equal(1, CountOf(prompt.Positive, "pearl-grey feathers"));
    }

    [Fact]
    public void Build_SceneWithoutCharacters_HasNoCharacterBlock()
    {
        var prompt = ImagePromptBuilder.Build(Scene("an empty meadow at noon"), null, null, null);

        Assert.Equal("an empty meadow at noon", prompt.Positive);
    }

    // ---- Scena: colori e illuminazione ----

    [Fact]
    public void Build_SceneColorsAndLighting_FollowTheActionInThatOrder()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("stands in a garden", "completely gray garden", "dim evening light", Pino), null, null, null);

        Assert.Equal(
            $"{Pigeon}, stands in a garden, completely gray garden, dim evening light", prompt.Positive);
    }

    [Fact]
    public void Build_EmptyColorsAndLighting_AreNotAdded()
    {
        var prompt = ImagePromptBuilder.Build(Scene("stands in a garden", "  ", "", Pino), null, null, null);

        Assert.Equal($"{Pigeon}, stands in a garden", prompt.Positive);
    }

    // ---- Profilo: priorità della scena e predefiniti ----

    [Fact]
    public void Build_SceneColors_TakePriorityOverTheProfilePalette()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", colors: "completely gray garden"), Profile(), null, null);

        Assert.Contains("completely gray garden", prompt.Positive);
        Assert.DoesNotContain("pastel colors", prompt.Positive);
        Assert.DoesNotContain("sage green", prompt.Positive);
        Assert.DoesNotContain("blush pink", prompt.Positive);
    }

    [Fact]
    public void Build_SceneLighting_TakesPriorityOverTheProfileLighting()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", lighting: "dim evening light"), Profile(), null, null);

        Assert.Contains("dim evening light", prompt.Positive);
        Assert.DoesNotContain("warm natural light", prompt.Positive);
    }

    [Fact]
    public void Build_EmptySceneColorsAndLighting_FallBackToTheProfilePaletteAndLighting()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden"), Profile(), null, null);

        Assert.Equal(
            "in a garden, pastel colors, sage green, blush pink, warm natural light, " +
            "3D animated film style, soft PBR rendering",
            prompt.Positive);
    }

    [Fact]
    public void Build_ColorsFromTheSceneAndLightingFromTheProfile_AreCombinedPerField()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", colors: "gray garden"), Profile(), null, null);

        Assert.Contains("gray garden", prompt.Positive);
        Assert.DoesNotContain("pastel colors", prompt.Positive);
        Assert.Contains("warm natural light", prompt.Positive); // la scena non specifica la luce

        var prompt2 = ImagePromptBuilder.Build(Scene("in a garden", lighting: "dim light"), Profile(), null, null);
        Assert.Contains("pastel colors", prompt2.Positive); // la scena non specifica i colori
        Assert.DoesNotContain("warm natural light", prompt2.Positive);
    }

    [Fact]
    public void Build_StyleAndTechnique_AreAlwaysPresentEvenWhenTheSceneDefinesColorsAndLighting()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", "gray garden", "dim light", Pino), Profile(), null, null);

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
        var prompt = ImagePromptBuilder.Build(Scene("in a garden", "gray garden"), null, "high detail", "blurry");

        Assert.Equal("in a garden, gray garden, high detail", prompt.Positive);
    }

    // ---- Ordine e pulizia ----

    [Fact]
    public void Build_FullOrder_CharactersActionColorsLightingStyleTechniqueSuffix()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("talk in a garden", "gray garden", "dim light", Pino, Briciola),
            Profile(), "high detail", "blurry");

        Assert.Equal(
            $"{Pigeon}. {Rabbit}, talk in a garden, gray garden, dim light, " +
            "3D animated film style, soft PBR rendering, high detail",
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
        var prompt = ImagePromptBuilder.Build(
            Scene("  stands in a garden. ", " gray garden; ", " dim light, ", new CharacterDescription("A", " red fox, white tail. ")),
            Profile(style: " 3D style, ", technique: "soft rendering."), " high detail. ", null);

        Assert.Equal(
            "red fox, white tail, stands in a garden, gray garden, dim light, 3D style, soft rendering, high detail",
            prompt.Positive);
        Assert.DoesNotContain(",,", prompt.Positive);
        Assert.DoesNotContain(", ,", prompt.Positive);
        Assert.DoesNotContain(" .", prompt.Positive);
    }

    [Fact]
    public void Build_RemovesRepeatedSegmentsIgnoringCase()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", colors: "Gray Garden"), Profile(style: "gray garden", technique: ""), null, null);

        Assert.Equal(1, CountOf(prompt.Positive.ToLowerInvariant(), "gray garden"));
    }

    [Fact]
    public void Build_AddsNoWordsOfItsOwn()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", "y", "z", new CharacterDescription("A", "a")), new VisualSnapshot("P", "s", "t", "", "", ""), "u", "n");

        Assert.Equal("a, x, y, z, s, t, u", prompt.Positive);
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var scene = Scene("x", "y", "z", Pino, Briciola);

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

    // ---- SceneText (descrizione inglese effettivamente usata) ----

    [Fact]
    public void Build_SceneText_ContainsCharactersActionColorsAndLightingButNoStyle()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("in a garden", "gray garden", "dim light", Pino), Profile(), "high detail", null);

        Assert.Equal($"{Pigeon}, in a garden, gray garden, dim light", prompt.SceneText);
        Assert.StartsWith(prompt.SceneText!, prompt.Positive, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_SceneText_IncludesProfileDefaultsWhenTheyAreUsed()
    {
        var prompt = ImagePromptBuilder.Build(Scene("in a garden"), Profile(), null, null);

        Assert.Equal("in a garden, pastel colors, sage green, blush pink, warm natural light", prompt.SceneText);
    }

    // ---- Negative prompt (invariato) ----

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
    public void Build_NegativePromptDoesNotDependOnTheSceneContent()
    {
        var a = ImagePromptBuilder.Build(Scene("x", "gray", "dim", Pino), Profile(), null, "blurry");
        var b = ImagePromptBuilder.Build(Scene("y"), Profile(), null, "blurry");

        Assert.Equal(a.Negative, b.Negative);
    }

    // ---- Argomenti non validi ----

    [Fact]
    public void Build_SceneWithoutCharactersAndDescription_Throws()
    {
        Assert.Throws<ArgumentException>(() => ImagePromptBuilder.Build(Scene(" "), Profile(), null, null));
        Assert.Throws<ArgumentNullException>(() => ImagePromptBuilder.Build(null!, Profile(), null, null));
    }

    [Fact]
    public void Build_IgnoresCharactersWithoutDescription()
    {
        var prompt = ImagePromptBuilder.Build(
            Scene("x", characters: new[] { new CharacterDescription("Ombra", "  "), Pino }), null, null, null);

        Assert.Equal($"{Pigeon}, x", prompt.Positive);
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
