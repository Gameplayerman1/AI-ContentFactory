using System.Text.Json;
using System.Text.RegularExpressions;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Images;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

public class SceneDescriptionTranslationTests
{
    private static readonly IReadOnlyList<SceneDescriptionInput> Scenes = new[]
    {
        new SceneDescriptionInput(1, "Pino, un piccolo piccione, vola sopra un bosco alla luce del mattino."),
        new SceneDescriptionInput(2, "Pino e Briciola nel giardino\r\ncon fiori grigi, senza nuvole."),
        new SceneDescriptionInput(3, "Briciola, un coniglietto, saluta Pino con la zampa.")
    };

    private static readonly SubjectSpec Pino = TranslationResponses.Pino;
    private static readonly SubjectSpec Briciola = TranslationResponses.Briciola;
    private static readonly SubjectSpec[] Catalog = { Pino, Briciola };

    private static SceneSubjectSpec S(string id, string action = "", string position = "") => new(id, action, position);

    private static readonly SceneSpec D1 = new(1, "a forest below", new[] { S("s1", "flying") });

    private static readonly SceneSpec D2 = new(
        2, "a garden", new[] { S("s1", "standing", "on the left"), S("s2", "sitting", "on the right") });

    private static readonly SceneSpec D3 = new(3, "an open field", new[] { S("s2", "waving one paw"), S("s1") });

    // Risposta valida con le scene predefinite, in cui alcune sono sostituite (per ordine).
    private static string Json(SubjectSpec[]? catalog = null, params SceneSpec[] replacements)
    {
        var scenes = new[] { D1, D2, D3 }
            .Select(d => replacements.FirstOrDefault(r => r.Order == d.Order) ?? d)
            .Concat(replacements.Where(r => r.Order > 3));
        return TranslationResponses.Json(scenes, catalog ?? Catalog);
    }

    private readonly FakeTextGenerator _generator = new();
    private readonly SceneDescriptionTranslator _translator;

    public SceneDescriptionTranslationTests()
    {
        _translator = new SceneDescriptionTranslator(_generator);
    }

    private static string InstructionsOf(TranslationPrompt prompt)
        => prompt.System + prompt.User[prompt.User.IndexOf("TASK", StringComparison.Ordinal)..];

    // Risposta non valida: due tentativi, errore specifico sia nell'eccezione sia nel secondo prompt.
    private async Task AssertRejectedAsync(string response, string fragment)
    {
        _generator.Response = response;

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Contains(fragment, ex.Message);
        Assert.Equal(2, _generator.Calls);
        Assert.DoesNotContain("CORRECTIONS REQUIRED", _generator.UserPrompts[0]);
        Assert.Contains("CORRECTIONS REQUIRED", _generator.UserPrompts[1]);
        Assert.Contains(fragment, _generator.UserPrompts[1]);
    }

    // ---- Prompt ----

    [Fact]
    public void Version_IsFour()
    {
        Assert.Equal(4, SceneDescriptionTranslationPrompt.Version);
        Assert.Equal(4, SceneTranslationFile.CurrentVersion);
        Assert.Equal(5, SceneImageFingerprint.PipelineVersion);
    }

    [Fact]
    public void Prompt_ListsEverySceneInOrderWithItsOwnNumber()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        var first = prompt.IndexOf("Scene 1: Pino, un piccolo piccione", StringComparison.Ordinal);
        var second = prompt.IndexOf("Scene 2: Pino e Briciola nel giardino con fiori grigi, senza nuvole.", StringComparison.Ordinal);
        var third = prompt.IndexOf("Scene 3: Briciola", StringComparison.Ordinal);

        Assert.True(first >= 0 && first < second && second < third);
    }

    [Fact]
    public void Prompt_DefinesTheCatalogWithIdsRefsAndAtomicOrderedTraits()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("the catalog of the individual recurring visual subjects", prompt);
        Assert.Contains("A crowd or a set of interchangeable items without individual identity is NOT a subject", prompt);
        Assert.Contains("\"id\": a short unique identifier", prompt);
        Assert.Contains("\"ref\": the plain common noun phrase", prompt);
        Assert.Contains("it must be unique in the catalog", prompt);
        Assert.Contains("exactly ONE atomic feature", prompt);
        Assert.Contains("Write a color inside the trait of the feature it belongs to", prompt);
        Assert.Contains("Order the traits by importance", prompt);
        Assert.Contains("Visible features only", prompt);
        Assert.Contains("never invent features and never merge different subjects", prompt);
    }

    [Fact]
    public void Prompt_DefinesTheSceneFieldsIncludingGroupsObjectsAndInteractions()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("The action must NOT mention any other subject, group or object", prompt);
        Assert.Contains("including the parts of the body involved", prompt);
        Assert.Contains("\"groups\": visual groups without individual identity", prompt);
        Assert.Contains("\"objects\": the notable objects", prompt);
        Assert.Contains("\"actor\" is the id of the element that acts", prompt);
        Assert.Contains("every element is written only as a placeholder in braces", prompt);
        Assert.Contains("A mutual relation is written once", prompt);
        Assert.Contains("without repeating anything stated in the actions", prompt);
        Assert.Contains("Never build it from the colors of single elements", prompt);
        Assert.Contains("Never infer it from the setting or the mood", prompt);
        Assert.Contains("explicitly says must NOT appear", prompt);
    }

    [Fact]
    public void Prompt_RequiresLiteralEvidenceAndForbidsInvention()
    {
        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes).User;

        Assert.Contains("Evidence rule:", prompt);
        Assert.Contains("exact quotation copied from the original scene description", prompt);
        Assert.Contains("Never fill an optional field just to fill it", prompt);
        Assert.Contains("write only things that an image can show", prompt);
        Assert.Contains("no references to other scenes", prompt);
        Assert.Contains("Never use a proper name outside the \"name\" fields", prompt);
        Assert.Contains("Do not add subjects, objects, colors, lighting or details", prompt);
        Assert.Contains("Do not mention the art style or the rendering technique", prompt);
    }

    [Fact]
    public void Prompt_InstructionsAreEntirelyInEnglish()
    {
        var instructions = InstructionsOf(SceneDescriptionTranslationPrompt.Build(Scenes));

        // Nessuna parola italiana comune nelle istruzioni (le descrizioni di prova delle scene sono escluse).
        foreach (var word in new[] { " il ", " lo ", " la ", " che ", " non ", " con ", " della ", " sono ", " una ", " nel ", " gli " })
        {
            Assert.DoesNotContain(word, instructions, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(instructions, c => Assert.True(c < 128, $"Carattere non ASCII nelle istruzioni: '{c}'"));
    }

    [Fact]
    public void Prompt_IsDeterministic()
    {
        Assert.Equal(
            SceneDescriptionTranslationPrompt.Build(Scenes),
            SceneDescriptionTranslationPrompt.Build(Scenes));
    }

    [Theory]
    [InlineData("animal")]
    [InlineData("animals")]
    [InlineData("creature")]
    [InlineData("species")]
    [InlineData("rabbit")]
    [InlineData("bird")]
    [InlineData("pigeon")]
    [InlineData("garden")]
    [InlineData("fairy")]
    [InlineData("child")]
    [InlineData("children")]
    [InlineData("kids")]
    [InlineData("cartoon")]
    [InlineData("YouTube")]
    [InlineData("bow")]
    [InlineData("beak")]
    [InlineData("wing")]
    [InlineData("wings")]
    [InlineData("ears")]
    [InlineData("flower")]
    [InlineData("flowers")]
    [InlineData("forest")]
    public void Prompt_InstructionsContainNoNicheVocabulary(string word)
    {
        var instructions = InstructionsOf(SceneDescriptionTranslationPrompt.Build(Scenes, new[] { "an example issue" }));

        Assert.False(
            Regex.IsMatch(instructions, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase),
            $"Le istruzioni contengono la parola specifica di una nicchia: \"{word}\".");
    }

    [Fact]
    public void Prompt_InstructionsDoNotDependOnTheScenesContent()
    {
        var other = new[] { new SceneDescriptionInput(1, "A red truck crosses a bridge.") };

        Assert.Equal(
            InstructionsOf(SceneDescriptionTranslationPrompt.Build(Scenes)),
            InstructionsOf(SceneDescriptionTranslationPrompt.Build(other)));
    }

    [Fact]
    public void Prompt_WithIssues_AppendsThemAtTheEnd_LimitedToTheMaximum()
    {
        var issues = Enumerable.Range(1, 40).Select(i => $"problem number {i}").ToList();

        var prompt = SceneDescriptionTranslationPrompt.Build(Scenes, issues).User;

        Assert.Contains("CORRECTIONS REQUIRED", prompt);
        Assert.Contains("- problem number 1", prompt);
        Assert.Contains($"- problem number {SceneDescriptionTranslationPrompt.MaxFeedbackIssues}", prompt);
        Assert.DoesNotContain($"- problem number {SceneDescriptionTranslationPrompt.MaxFeedbackIssues + 1}", prompt);
        Assert.True(prompt.IndexOf("CORRECTIONS REQUIRED", StringComparison.Ordinal) > prompt.IndexOf("TASK", StringComparison.Ordinal));
        Assert.DoesNotContain("CORRECTIONS REQUIRED", SceneDescriptionTranslationPrompt.Build(Scenes).User);
    }

    [Fact]
    public void Schema_IsValidJsonWithTheV4Structure()
    {
        using var doc = JsonDocument.Parse(SceneDescriptionTranslationPrompt.ResponseSchema);
        var root = doc.RootElement;

        Assert.Equal(
            new[] { "subjects", "scenes" },
            root.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());

        var subject = root.GetProperty("properties").GetProperty("subjects").GetProperty("items");
        Assert.Equal(
            new[] { "id", "name", "ref", "traits" },
            subject.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(
            new[] { "id", "name", "ref", "traits" },
            subject.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("array", subject.GetProperty("properties").GetProperty("traits").GetProperty("type").GetString());

        var scene = root.GetProperty("properties").GetProperty("scenes").GetProperty("items");
        Assert.Equal(
            new[] { "order", "framing", "subjects", "groups", "objects", "interactions", "environment", "palette", "lighting", "avoid" },
            scene.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(
            new[] { "order", "subjects", "environment" },
            scene.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());

        var interaction = scene.GetProperty("properties").GetProperty("interactions").GetProperty("items");
        Assert.Equal(
            new[] { "actor", "targets", "text" },
            interaction.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());

        Assert.Equal(
            SceneDescriptionTranslationPrompt.MaxAvoidTerms,
            scene.GetProperty("properties").GetProperty("avoid").GetProperty("maxItems").GetInt32());
        Assert.Equal(
            new[] { "term", "evidence" },
            scene.GetProperty("properties").GetProperty("avoid").GetProperty("items").GetProperty("required")
                .EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    // ---- Traduzione strutturata ----

    [Fact]
    public async Task Translate_ValidResponse_AllScenesWithASingleCall()
    {
        _generator.Response = Json();

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(1, _generator.Calls);
        Assert.Equal(new[] { 1, 2, 3 }, result.Scenes.Select(s => s.Order).ToArray());
        Assert.Equal(new[] { "a forest below", "a garden", "an open field" }, result.Scenes.Select(s => s.Environment).ToArray());
        Assert.Contains("Scene 3:", _generator.LastUserPrompt);
        Assert.DoesNotContain("CORRECTIONS REQUIRED", _generator.LastUserPrompt);
    }

    [Fact]
    public async Task Translate_ReturnsTheCatalogWithIdsRefsAndOrderedTraits()
    {
        _generator.Response = Json();

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(new[] { "s1", "s2" }, result.Subjects.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { "Pino", "Briciola" }, result.Subjects.Select(s => s.Name).ToArray());
        Assert.Equal(new[] { "pigeon", "rabbit" }, result.Subjects.Select(s => s.Ref).ToArray());
        Assert.Equal(Pino.Traits, result.Subjects[0].Traits.ToArray()); // stesso ordine, per importanza
    }

    [Fact]
    public async Task Translate_ReturnsTheSceneStructure_SubjectsGroupsObjectsInteractionsAndEvidenceFields()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "a hillside", new[] { S("s1", "flying", "above the hill") }, "wide shot",
                Lighting: new EvidenceSpec("morning light", "alla luce del mattino")),
            new SceneSpec(2, "a garden",
                new[] { S("s1", "standing", "on the left"), S("s2", "sitting", "on the right") },
                "two subjects side by side",
                Groups: new[] { new GroupSpec("g1", "butterflies", "many", new[] { "blue wings", "small size" }, "in the sky", "fluttering") },
                Objects: new[] { new ObjectSpec("o1", "flowers", new[] { "gray petals", "tall stems" }, "in the foreground") },
                Interactions: new[] { new InteractionSpec("s2", new[] { "o1" }, "{s2} looks at {o1}") },
                Palette: new EvidenceSpec("gray tones", "fiori grigi"),
                Avoid: new[] { new AvoidSpec("clouds", "senza nuvole") }));

        var result = await _translator.TranslateAsync(Scenes);

        var first = result.Scenes[0];
        Assert.Equal("wide shot", first.Framing);
        Assert.Equal(new SceneSubjectEntry("s1", "above the hill", "flying"), Assert.Single(first.Subjects));
        Assert.Equal("morning light", first.Lighting);
        Assert.Equal(string.Empty, first.Palette);

        var second = result.Scenes[1];
        Assert.Equal("two subjects side by side", second.Framing);
        Assert.Equal(new[] { "s1", "s2" }, second.Subjects.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { "on the left", "on the right" }, second.Subjects.Select(s => s.Position).ToArray());
        var group = Assert.Single(second.Groups);
        Assert.Equal(("g1", "butterflies", "many", "in the sky", "fluttering"), (group.Id, group.Ref, group.Count, group.Position, group.Action));
        Assert.Equal(new[] { "blue wings", "small size" }, group.Traits.ToArray());
        var obj = Assert.Single(second.Objects);
        Assert.Equal(("o1", "flowers", "in the foreground"), (obj.Id, obj.Ref, obj.Position));
        Assert.Equal(new[] { "gray petals", "tall stems" }, obj.Traits.ToArray());
        var interaction = Assert.Single(second.Interactions);
        Assert.Equal("s2", interaction.Actor);
        Assert.Equal(new[] { "o1" }, interaction.Targets.ToArray());
        Assert.Equal("{s2} looks at {o1}", interaction.Text);
        Assert.Equal("gray tones", second.Palette);
        Assert.Equal("clouds", Assert.Single(second.Avoid));
        Assert.Equal(string.Empty, second.Lighting);
    }

    [Fact]
    public async Task Translate_SceneWithoutSubjects_IsValid()
    {
        _generator.Response = Json(null, new SceneSpec(1, "an empty beach at the edge of the sea"));

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Empty(result.Scenes[0].Subjects);
        Assert.Empty(result.Scenes[0].Interactions);
        Assert.Equal("an empty beach at the edge of the sea", result.Scenes[0].Environment);
    }

    [Fact]
    public async Task Translate_SceneWithOnlyAGroup_IsValid()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "", Groups: new[] { new GroupSpec("g1", "people", "a crowd", new[] { "red hats" }) }));

        var result = await _translator.TranslateAsync(Scenes);

        var group = Assert.Single(result.Scenes[0].Groups);
        Assert.Equal("a crowd", group.Count);
        Assert.Equal(string.Empty, result.Scenes[0].Environment);
    }

    [Fact]
    public async Task Translate_SingleSubjectScene_HasAnActionAndNoInteraction()
    {
        _generator.Response = Json();

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal("flying", Assert.Single(result.Scenes[0].Subjects).Action);
        Assert.Empty(result.Scenes[0].Interactions);
    }

    [Fact]
    public async Task Translate_SubjectIdsAndPlaceholdersInADifferentCase_AreResolvedToTheCatalogSpelling()
    {
        _generator.Response = Json(null,
            new SceneSpec(2, "a garden", new[] { S("S1", "standing"), S("S2", "sitting"), S("s1", "ignored duplicate") },
                Interactions: new[]
                {
                    new InteractionSpec("S2", new[] { "S1" }, "{S2} greets {s1}"),
                    new InteractionSpec("s2", new[] { "s1" }, "{s2} greets {S1}") // la stessa relazione: una sola volta
                }));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[1];

        Assert.Equal(new[] { "s1", "s2" }, scene.Subjects.Select(s => s.Id).ToArray());
        Assert.Equal("standing", scene.Subjects[0].Action); // vale la prima occorrenza
        var interaction = Assert.Single(scene.Interactions);
        Assert.Equal("{s2} greets {s1}", interaction.Text);
    }

    [Fact]
    public async Task Translate_TraitsAreAtomizedDeduplicatedAndTrimmed_KeepingTheirOrder()
    {
        _generator.Response = Json(
            new[]
            {
                new SubjectSpec("s1", "Pino", "pigeon", " gray feathers, lilac chest ", "Peach Beak.", "gray feathers", "", "peach beak"),
                Briciola
            });

        var subject = (await _translator.TranslateAsync(Scenes)).Subjects[0];

        Assert.Equal(new[] { "gray feathers", "lilac chest", "Peach Beak" }, subject.Traits.ToArray());
    }

    // ---- Azioni libere ma senza ripetizioni ----

    [Fact]
    public async Task Translate_ActionWithBodyPartsAndCatalogTraitWords_IsAccepted()
    {
        // Le azioni descrivono liberamente movimenti e parti del corpo, anche se citano parole presenti nei tratti.
        _generator.Response = Json(null,
            new SceneSpec(1, "a hillside", new[] { S("s1", "opens the peach beak wide while raising the left arm and bending the knee") }));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[0];

        Assert.Contains("opens the peach beak wide", scene.Subjects[0].Action);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Translate_ActionSharingOnlyAShortCommonPhraseWithTheEnvironment_IsAccepted()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "in front of the house", new[] { S("s1", "stands in front of the door") }));

        await _translator.TranslateAsync(Scenes);

        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Translate_LowercaseWordEqualToACapitalizedNameInAnAction_IsAccepted()
    {
        _generator.Response = TranslationResponses.Json(
            new[] { D1 with { Subjects = new[] { S("s1", "turns green with envy") } }, D2, D3 },
            new SubjectSpec("s1", "Verde", "pigeon", "peach beak"), Briciola);

        await _translator.TranslateAsync(Scenes);

        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Translate_ActionMentioningAnotherSubject_IsRejectedAsAnInteraction()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Subjects = new[] { S("s1", "smiles at the rabbit") } }),
            "repeats \"rabbit\"");
    }

    [Fact]
    public async Task Translate_ActionRepeatingTheCategoryOfItsOwnSubject_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Subjects = new[] { S("s1", "the pigeon flies") } }),
            "repeats \"pigeon\"");
    }

    [Fact]
    public async Task Translate_ActionWithAProperName_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Subjects = new[] { S("s1", "Pino flies away") } }),
            "uses the proper name \"Pino\"");
    }

    [Fact]
    public async Task Translate_ActionWithAnIdOrPlaceholder_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Subjects = new[] { S("s1", "{s2} flies away") } }),
            "must not contain placeholders in braces");
    }

    [Fact]
    public async Task Translate_ActionRepeatingTheEnvironment_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Environment = "a green clearing with tall trees", Subjects = new[] { S("s1", "stands in a green clearing") } }),
            "repeats part of the environment");
    }

    // ---- Errori di validazione: un solo nuovo tentativo con errori specifici ----

    [Fact]
    public async Task Translate_UnknownSubjectIdInAScene_IsRejectedWithTheSpecificError()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Subjects = new[] { S("s1", "standing"), S("s9", "sitting") } }),
            "scene 2: the subject id \"s9\" is not in the catalog");
    }

    [Fact]
    public async Task Translate_CatalogErrors_AreRejected()
    {
        await AssertRejectedAsync(
            Json(new[] { Pino, new SubjectSpec("s1", "Other", "dog", "x") }),
            "the id is used by more than one subject");
    }

    [Fact]
    public async Task Translate_DuplicateRef_IsRejected()
    {
        await AssertRejectedAsync(
            Json(new[] { Pino, Briciola with { Ref = "pigeon" } }),
            "the ref \"pigeon\" is already used by another subject");
    }

    [Fact]
    public async Task Translate_TooLongRef_IsRejected()
    {
        await AssertRejectedAsync(
            Json(new[] { Pino with { Ref = "very large grey pigeon" }, Briciola }),
            "must be a short noun phrase of at most 3 words");
    }

    [Fact]
    public async Task Translate_SubjectWithoutTraitsOrDuplicateName_IsRejected()
    {
        await AssertRejectedAsync(
            Json(new[] { Pino, new SubjectSpec("s2", "Briciola", "rabbit") }),
            "has no traits");
    }

    [Fact]
    public async Task Translate_InvalidIdFormat_IsRejected()
    {
        await AssertRejectedAsync(
            Json(new[] { Pino with { Id = "1 x" }, Briciola }),
            "the id must be 2 to 16 letters or digits starting with a letter");
    }

    [Fact]
    public async Task Translate_MissingScene_IsRejected()
    {
        await AssertRejectedAsync(
            TranslationResponses.Json(new[] { D1, D2 }, Catalog), "scene 3 is missing");
    }

    [Fact]
    public async Task Translate_DuplicateOrUnrequestedScene_IsRejected()
    {
        await AssertRejectedAsync(
            TranslationResponses.Json(new[] { D1, D1, D2, D3 }, Catalog), "scene 1 appears more than once");
    }

    [Fact]
    public async Task Translate_UnrequestedScene_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, new SceneSpec(4, "an extra scene")), "scenes that were not requested");
    }

    [Fact]
    public async Task Translate_SceneWithNothing_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, new SceneSpec(2)), "scene 2 has no subjects, groups, objects or environment");
    }

    [Fact]
    public async Task Translate_InvalidInteractions_AreRejectedWithSpecificErrors()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s2", new[] { "s1" }, "{s2} greets") } }),
            "the text must contain exactly one placeholder for the actor and for each target");
    }

    [Fact]
    public async Task Translate_InteractionWithUnknownActor_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s7", new[] { "s1" }, "{s7} greets {s1}") } }),
            "the actor \"s7\" is not an element of this scene");
    }

    [Fact]
    public async Task Translate_InteractionWithoutTargetOrOnItself_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s2", Array.Empty<string>(), "{s2} waves") } }),
            "at least one target");
    }

    [Fact]
    public async Task Translate_InteractionOnItself_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s2", new[] { "s2" }, "{s2} touches {s2}") } }),
            "an element cannot act on itself");
    }

    [Fact]
    public async Task Translate_InteractionWithAPlaceholderOfAnotherScene_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s2", new[] { "s1" }, "{s2} greets {s1} and {o9}") } }),
            "the placeholder {o9} is not an element of this scene");
    }

    [Fact]
    public async Task Translate_InteractionTextWithACategoryOrName_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D2 with { Interactions = new[] { new InteractionSpec("s2", new[] { "s1" }, "{s2} greets {s1} the pigeon") } }),
            "repeats \"pigeon\"");
    }

    [Fact]
    public async Task Translate_GroupAndObjectErrors_AreRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Groups = new[] { new GroupSpec("g1", "pigeon") } }),
            "already used by \"s1\" in this scene");
    }

    [Fact]
    public async Task Translate_GroupIdEqualToASubjectId_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Groups = new[] { new GroupSpec("s1", "people") } }),
            "the id is already used by a subject or another element of the scene");
    }

    [Fact]
    public async Task Translate_TwoObjectsWithTheSameRef_AreRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Objects = new[] { new ObjectSpec("o1", "cup"), new ObjectSpec("o2", "cup") } }),
            "make every ref unique");
    }

    [Fact]
    public async Task Translate_ProperNameInEnvironmentOrFraming_IsRejected()
    {
        await AssertRejectedAsync(
            Json(null, D1 with { Environment = "Pino's favourite hill" }),
            "uses the proper name \"Pino\"");
    }

    [Theory]
    [InlineData("questo non è json", "not a valid JSON")]
    [InlineData("null", "The answer is empty")]
    [InlineData("{}", "scene 1 is missing")]
    [InlineData("""{ "subjects": [], "scenes": [] }""", "scene 2 is missing")]
    public async Task Translate_UnusableResponse_IsRejectedAfterTheSingleRetry_AndNeverFallsBackToTheOriginalText(
        string response, string fragment)
    {
        await AssertRejectedAsync(response, fragment);
    }

    [Fact]
    public async Task Translate_FirstAnswerInvalidSecondValid_RetriesOnceWithTheSpecificErrors()
    {
        _generator.Enqueue(Json(null, D1 with { Subjects = new[] { S("s1", "smiles at the rabbit") } }));
        _generator.Enqueue(Json());

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(2, _generator.Calls);
        Assert.Equal("flying", Assert.Single(result.Scenes[0].Subjects).Action);
        Assert.DoesNotContain("CORRECTIONS REQUIRED", _generator.UserPrompts[0]);
        Assert.Contains("CORRECTIONS REQUIRED", _generator.UserPrompts[1]);
        Assert.Contains("repeats \"rabbit\"", _generator.UserPrompts[1]);
        Assert.Equal(_generator.SystemPrompts[0], _generator.SystemPrompts[1]);
    }

    [Fact]
    public async Task Translate_NeverMoreThanOneRetry()
    {
        _generator.Response = "{}";

        await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Equal(SceneDescriptionTranslator.MaxAttempts, _generator.Calls);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task Translate_GeneratorFails_PropagatesTheErrorWithoutRetrying()
    {
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Translate_GeneratorFailsOnTheRetry_PropagatesThatError()
    {
        _generator.Enqueue("{}");
        _generator.EnqueueFailure(new TextGenerationException("Timeout"));

        var ex = await Assert.ThrowsAsync<TextGenerationException>(() => _translator.TranslateAsync(Scenes));

        Assert.Equal("Timeout", ex.Message);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task Translate_NoScenes_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _translator.TranslateAsync(Array.Empty<SceneDescriptionInput>()));

        Assert.Equal(0, _generator.Calls);
    }

    // ---- Evidenze letterali ----

    [Fact]
    public async Task Translate_LightingWithLiteralEvidence_IsKept_IgnoringCaseAndSpaces()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "a hill", new[] { S("s1", "flying") },
                Lighting: new EvidenceSpec("morning light", "ALLA  luce  del MATTINO")));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[0];

        Assert.Equal("morning light", scene.Lighting);
    }

    [Theory]
    [InlineData("bright light", "")]
    [InlineData("bright light", "una giornata di sole")]
    [InlineData("bright light", "x")]
    public async Task Translate_LightingWithoutLiteralEvidence_IsDiscardedWithoutError(string value, string evidence)
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "a hill", new[] { S("s1", "flying") }, Lighting: new EvidenceSpec(value, evidence)));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[0];

        Assert.Equal(string.Empty, scene.Lighting);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Translate_PaletteWithoutEvidence_IsDiscarded_AndWithEvidenceKept()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "a hill", Palette: new EvidenceSpec("pastel tones", "colori pastello")),
            new SceneSpec(2, "a garden", Palette: new EvidenceSpec("gray tones", "fiori grigi")));

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(string.Empty, result.Scenes[0].Palette);
        Assert.Equal("gray tones", result.Scenes[1].Palette);
    }

    [Fact]
    public async Task Translate_AvoidWithoutEvidence_IsDiscarded_ForExampleInventedMoodTerms()
    {
        _generator.Response = Json(null,
            new SceneSpec(1, "a hill", Avoid: new[]
            {
                new AvoidSpec("happy mood", ""),
                new AvoidSpec("bright light", "luce intensa"),
                new AvoidSpec("clouds", "luce del mattino")
            }));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[0];

        Assert.Equal("clouds", Assert.Single(scene.Avoid));
    }

    [Fact]
    public async Task Translate_AvoidIsDistinctLimitedToThreeAndNeverContradictsAPresentElement()
    {
        _generator.Response = Json(null,
            new SceneSpec(2, "a garden", new[] { S("s1", "standing") },
                Avoid: new[]
                {
                    new AvoidSpec("clouds", "senza nuvole"), new AvoidSpec("CLOUDS", "senza nuvole"),
                    new AvoidSpec("pigeon", "giardino"), // contraddice un elemento presente
                    new AvoidSpec("rain", "nuvole"), new AvoidSpec("fog", "giardino"), new AvoidSpec("snow", "fiori"),
                    new AvoidSpec("hail", "grigi")
                }));

        var scene = (await _translator.TranslateAsync(Scenes)).Scenes[1];

        Assert.Equal(new[] { "clouds", "rain", "fog" }, scene.Avoid.ToArray());
    }

    [Fact]
    public async Task Translate_NothingOptionalInTheDescription_NothingIsInvented()
    {
        _generator.Response = Json();

        var result = await _translator.TranslateAsync(Scenes);

        Assert.All(result.Scenes, s => Assert.Equal(string.Empty, s.Lighting));
        Assert.All(result.Scenes, s => Assert.Equal(string.Empty, s.Palette));
        Assert.All(result.Scenes, s => Assert.Empty(s.Avoid));
    }

    [Fact]
    public async Task Translate_ReturnsScenesInTheRequestedOrderEvenIfTheModelReordersThem()
    {
        _generator.Response = TranslationResponses.Json(new[] { D3, D1, D2 }, Catalog);

        var result = await _translator.TranslateAsync(Scenes);

        Assert.Equal(new[] { 1, 2, 3 }, result.Scenes.Select(s => s.Order).ToArray());
    }
}
