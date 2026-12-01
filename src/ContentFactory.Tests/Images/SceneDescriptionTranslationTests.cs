using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Images;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

public class SceneDescriptionTranslationTests
{
    private static readonly IReadOnlyList<SceneDescriptionInput> Scenes = new[]
    {
        new SceneDescriptionInput(1, "Pino, un piccolo piccione, vola sopra un bosco."),
        new SceneDescriptionInput(2, "Pino atterra in un giardino\r\ncon fiori grigi."),
        new SceneDescriptionInput(3, "Briciola, un coniglietto, saluta Pino.")
    };

    private static readonly (string Name, string Description)[] Catalog =
    {
        ("Pino", "small pigeon, pearl-grey feathers, lilac chest"),
        ("Briciola", "cream rabbit, blue bow on one ear")
    };

    private readonly FakeTextGenerator _generator = new();
    private readonly SceneDescriptionTranslator _translator;

    public SceneDescriptionTranslationTests()
    {
        _translator = new SceneDescriptionTranslator(_generator);
    }

    private static string InstructionsOf(TranslationPrompt prompt)
        => prompt.System + prompt.User[prompt.User.IndexOf("TASK", StringComparison.Ordinal)..];

    // ---- Prompt ----

    [Fact]
    public void Version_IsTwo()
    {
        Assert.Equal(2, SceneDescriptionTranslationPrompt.Version);
        Assert.Equal(2, SceneTranslationFile.CurrentVersion);
    }

    [Fact]
    public void Prompt_ListsEverySceneInOrderWithItsOwnNumber()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        var first = prompt.IndexOf("Scene 1: Pino, un piccolo piccione", StringComparison.Ordinal);
        var second = prompt.IndexOf("Scene 2: Pino atterra in un giardino con fiori grigi.", StringComparison.Ordinal);
        var third = prompt.IndexOf("Scene 3: Briciola", StringComparison.Ordinal);

        Assert.True(first >= 0 && first < second && second < third);
    }

    [Fact]
    public void Prompt_DefinesACanonicalCatalogOfVisiblePhysicalFeaturesOnly()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("canonical catalog", prompt);
        Assert.Contains("every individual character that appears in any scene", prompt);
        Assert.Contains("visible, distinctive physical features", prompt);
        Assert.Contains("compact tag-like phrase, not a sentence", prompt);
        Assert.Contains("No personality, mood, expression, behavior or backstory", prompt);
        Assert.Contains("visually distinguishable from the others", prompt);
        Assert.Contains("never invent features or characters", prompt);
        Assert.Contains("never merge different characters", prompt);
    }

    [Fact]
    public void Prompt_DefinesTheFourSceneFields()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("\"characters\": the names of the catalog characters present in the scene", prompt);
        Assert.Contains("Never list a name that is not in the catalog", prompt);
        Assert.Contains("\"description\": the actions and the environment of the scene", prompt);
        Assert.Contains("Do NOT repeat the physical features of the catalog characters", prompt);
        Assert.Contains("Never use a character's name", prompt);
        Assert.Contains("\"colors\": the colors that the scene explicitly requires", prompt);
        Assert.Contains("\"lighting\": the lighting that the scene explicitly requires", prompt);
        Assert.Contains("Use an empty string if the scene", prompt);
    }

    [Fact]
    public void Prompt_ForbidsInventionAndNonVisualText_WithoutAWordLimit()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("Do not add characters, colors, lighting or environmental details", prompt);
        Assert.Contains("write only things that an image can show", prompt);
        Assert.Contains("no references to other scenes", prompt);
        Assert.Contains("Do not mention the art style or the rendering technique", prompt);
        Assert.DoesNotContain("words", prompt[prompt.IndexOf("TASK", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void Prompt_InstructionsAreEntirelyInEnglish()
    {
        var instructions = InstructionsOf(SceneDescriptionTranslationPrompt.Build(Scenes));

        // Nessuna parola italiana comune nelle istruzioni (le descrizioni di prova delle scene sono escluse).
        // (Parole italiane che non esistono in inglese: " per " è omessa perché è anche una parola inglese.)
        foreach (var word in new[] { " il ", " lo ", " la ", " che ", " non ", " con ", " della ", " sono ", " una ", " nel ", " gli " })
        {
            Assert.DoesNotContain(word, instructions, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(instructions, c => Assert.True(c < 128, $"Carattere non ASCII nelle istruzioni: '{c}'"));
    }

    [Fact]
    public void Prompt_IsGenericAndDeterministic()
    {
        var a = SceneDescriptionTranslationPrompt.Build(Scenes);
        var b = SceneDescriptionTranslationPrompt.Build(Scenes);

        Assert.Equal(a, b);

        // Le istruzioni non contengono riferimenti a nicchie, pubblici o stili specifici.
        var instructions = InstructionsOf(a);
        foreach (var word in new[] { "children", "kids", "fairy", "science", "cartoon", "pigeon", "YouTube" })
        {
            Assert.DoesNotContain(word, instructions, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Schema_IsValidJsonWithCharactersBeforeScenesAndAllSceneFieldsRequired()
    {
        using var doc = JsonDocument.Parse(SceneDescriptionTranslationPrompt.ResponseSchema);
        var root = doc.RootElement;

        Assert.Equal(
            new[] { "characters", "scenes" },
            root.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());

        var scene = root.GetProperty("properties").GetProperty("scenes").GetProperty("items");
        Assert.Equal(
            new[] { "order", "characters", "description", "colors", "lighting" },
            scene.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(
            new[] { "order", "characters", "description", "colors", "lighting" },
            scene.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("array", scene.GetProperty("properties").GetProperty("characters").GetProperty("type").GetString());
    }

    // ---- Traduzione strutturata ----

    [Fact]
    public async Task Translate_AllScenesWithASingleCall()
    {
        _generator.Response = TranslationResponses.Json(
            Scenes.Select(s => new SceneSpec(s.Order, $"English {s.Order}", new[] { "Pino" })), Catalog);

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(1, _generator.Calls);
        Assert.Equal(new[] { "English 1", "English 2", "English 3" }, result.Scenes.Select(s => s.Description).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, result.Scenes.Select(s => s.Order).ToArray());
        Assert.Contains("Scene 3:", _generator.LastUserPrompt);
    }

    [Fact]
    public async Task Translate_ReturnsStructuredScenesWithCharactersColorsAndLighting()
    {
        _generator.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "flies over a forest", new[] { "Pino" }, "", "bright morning light"),
                new SceneSpec(2, "stands in a garden", new[] { "Pino", "Briciola" }, "completely gray garden", ""),
                new SceneSpec(3, "an empty meadow")
            },
            Catalog);

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(new[] { "Pino" }, result.Scenes[0].Characters);
        Assert.Equal("bright morning light", result.Scenes[0].Lighting);
        Assert.Equal(string.Empty, result.Scenes[0].Colors);
        Assert.Equal(new[] { "Pino", "Briciola" }, result.Scenes[1].Characters);
        Assert.Equal("completely gray garden", result.Scenes[1].Colors);
        Assert.Empty(result.Scenes[2].Characters); // scena senza personaggi
        Assert.Equal(new[] { "Pino", "Briciola" }, result.Characters.Select(c => c.Name).ToArray());
    }

    [Fact]
    public async Task Translate_CatalogDescriptionsArePassedThroughUnchanged()
    {
        _generator.Response = TranslationResponses.Json(
            Scenes.Select(s => new SceneSpec(s.Order, "x", new[] { "Briciola" })), Catalog);

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(
            Catalog.Select(c => new CharacterDescription(c.Name, c.Description)).ToArray(),
            result.Characters.ToArray());
    }

    [Fact]
    public async Task Translate_NameInADifferentCase_IsResolvedToTheCatalogSpellingWithoutDuplicates()
    {
        _generator.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "one", new[] { "pino", "PINO", " Briciola " }),
                new SceneSpec(2, "two"),
                new SceneSpec(3, "three")
            },
            Catalog);

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(new[] { "Pino", "Briciola" }, result.Scenes[0].Characters);
    }

    [Fact]
    public async Task Translate_UnknownCharacterInAScene_ThrowsValidationError()
    {
        _generator.Response = TranslationResponses.Json(
            new[]
            {
                new SceneSpec(1, "one", new[] { "Pino" }),
                new SceneSpec(2, "two", new[] { "Pino", "Fantasma" }),
                new SceneSpec(3, "three")
            },
            Catalog);

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Contains("scena 2", ex.Message);
        Assert.Contains("Fantasma", ex.Message);
        Assert.Contains("catalogo", ex.Message);
        Assert.Equal(1, _generator.Calls); // nessun nuovo tentativo né ripiego
    }

    [Fact]
    public async Task Translate_SceneCitingACharacterThatWasDroppedFromTheCatalog_Throws()
    {
        // "Ombra" non ha descrizione: la voce incompleta è scartata, quindi nessuna scena può citarla.
        _generator.Response = TranslationResponses.Json(
            Scenes.Select(s => new SceneSpec(s.Order, "x", new[] { "Ombra" })),
            ("Pino", "small pigeon"), ("Ombra", "   "));

        await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));
    }

    [Fact]
    public async Task Translate_DropsIncompleteCatalogEntriesButKeepsTheValidOnes()
    {
        _generator.Response = TranslationResponses.Json(
            Scenes.Select(s => new SceneSpec(s.Order, "x", new[] { "Pino" })),
            ("  Pino ", "  small pigeon  "), ("", "senza nome"), ("Ombra", "   "));

        var result = await _translator.TranslateAsync(Scenes);

        var character = Assert.Single(result.Characters);
        Assert.Equal(("Pino", "small pigeon"), (character.Name, character.Description));
    }

    [Fact]
    public async Task Translate_DuplicateCatalogName_Throws()
    {
        _generator.Response = TranslationResponses.Json(
            Scenes.Select(s => new SceneSpec(s.Order, "x")),
            ("Pino", "small pigeon"), ("pino", "another bird"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Contains("più volte", ex.Message);
    }

    [Fact]
    public async Task Translate_TrimsAllTextFieldsAndTreatsMissingOnesAsEmpty()
    {
        _generator.Response = """
            { "characters": [],
              "scenes": [
                { "order": 1, "characters": null, "description": "  one  ", "colors": "  gray  ", "lighting": "  dim light " },
                { "order": 2, "description": "two" },
                { "order": 3, "characters": [], "description": "three", "colors": null, "lighting": null } ] }
            """;

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(("one", "gray", "dim light"), (result.Scenes[0].Description, result.Scenes[0].Colors, result.Scenes[0].Lighting));
        Assert.Equal((string.Empty, string.Empty), (result.Scenes[1].Colors, result.Scenes[1].Lighting));
        Assert.All(result.Scenes, s => Assert.Empty(s.Characters));
    }

    [Fact]
    public async Task Translate_ReturnsScenesInTheRequestedOrderEvenIfTheModelReordersThem()
    {
        _generator.Response = TranslationResponses.Json(new[] { (3, "three"), (1, "one"), (2, "two") });

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(new[] { "one", "two", "three" }, result.Scenes.Select(s => s.Description).ToArray());
    }

    [Fact]
    public async Task Translate_SceneMissingFromTheResponse_Throws()
    {
        _generator.Response = TranslationResponses.Json(new[] { (1, "one"), (2, "two") });

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Contains("manca la scena 3", ex.Message);
    }

    [Fact]
    public async Task Translate_EmptyDescription_Throws()
    {
        _generator.Response = TranslationResponses.Json(new[] { (1, "one"), (2, "  "), (3, "three") });

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Contains("scena 2", ex.Message);
    }

    [Fact]
    public async Task Translate_DuplicateOrUnexpectedScene_Throws()
    {
        _generator.Response = TranslationResponses.Json(new[] { (1, "one"), (1, "uno"), (2, "two"), (3, "three") });
        await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        _generator.Response = TranslationResponses.Json(new[] { (1, "one"), (2, "two"), (3, "three"), (4, "four") });
        await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));
    }

    [Theory]
    [InlineData("questo non è json")]
    [InlineData("{}")]
    [InlineData("""{ "characters": [], "scenes": [] }""")]
    public async Task Translate_UnusableResponse_ThrowsAndNeverFallsBackToTheOriginalText(string response)
    {
        _generator.Response = response;

        await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Equal(1, _generator.Calls); // nessun nuovo tentativo automatico
    }

    [Fact]
    public async Task Translate_GeneratorFails_PropagatesTheError()
    {
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
    }

    [Fact]
    public async Task Translate_NoScenes_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _translator.TranslateAsync(Array.Empty<SceneDescriptionInput>()));

        Assert.Equal(0, _generator.Calls);
    }
}
