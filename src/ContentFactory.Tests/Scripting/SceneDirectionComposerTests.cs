using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

/// <summary>
/// Composizione della descrizione visiva: inquadratura, soggetti nell'ordine di <c>present</c> (con i tratti del cast
/// solo nella frase del loro soggetto), ambiente. L'evento non viene scritto, salvo come ripiego.
/// </summary>
public class SceneDirectionComposerTests
{
    private static readonly CastMember Lilli = new("Lilli", new[] { "piccolo piccione", "piume grigio-perla" });
    private static readonly CastMember Pippo = new("Pippo", new[] { "coniglietto", "pelo crema." });
    private static readonly CastMember Garden = new("Giardino", new[] { "aiuole fiorite", "vialetto di ghiaia" });
    private static readonly CastMember[] Cast = { Lilli, Pippo, Garden };

    private static readonly SceneShot MediumShot = SceneShot.FromModel("piano medio", "livello degli occhi", "frontale");

    private static DirectedScene Scene(
        SceneShot? shot = null, string[]? present = null, SceneElement[]? elements = null, string setting = "",
        string sceneEvent = "Evento della scena")
        => new(sceneEvent, shot, present ?? Array.Empty<string>(), elements ?? Array.Empty<SceneElement>(), setting);

    private static SceneElement El(string subject, string? text) => new(subject, text);

    // ---- Struttura ----

    [Fact]
    public void Compose_ShotThenSubjectsThenSetting_WithTraitsOnlyInTheSubjectSentences()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot,
            new[] { "Lilli", "Pippo" },
            new[]
            {
                El("Lilli", "ala protesa verso Pippo"),
                El("Pippo", "guarda il fiore")
            },
            "Un prato aperto"));

        Assert.Equal(
            "Piano medio, livello degli occhi, frontale. " +
            "Lilli (piccolo piccione, piume grigio-perla) in primo piano, ala protesa verso Pippo. " +
            "Pippo (coniglietto, pelo crema): guarda il fiore. " +
            "Un prato aperto.",
            text);
    }

    [Fact]
    public void Compose_TraitsAppearOnlyOnce_NeverInShotSettingOrOtherSubjectsText()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot,
            new[] { "Lilli" },
            new[] { El("Lilli", "guarda Pippo nel Giardino") },
            "Il Giardino è deserto"));

        Assert.Equal(1, Count(text, "piccolo piccione"));
        Assert.DoesNotContain("coniglietto", text); // Pippo non è presente: nessun tratto
        Assert.DoesNotContain("aiuole fiorite", text); // il luogo non è presente: nessun tratto
        Assert.Contains("guarda Pippo nel Giardino", text); // il nome resta com'è scritto dal modello
    }

    // ---- Ordine di present ----

    [Fact]
    public void Compose_KeepsTheOrderOfPresent_RegardlessOfTheOrderOfTheElements()
    {
        // Gli elementi arrivano in ordine diverso da present: conta solo present.
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null,
            new[] { "Lilli", "Pippo", "Giardino" },
            new[]
            {
                El("Giardino", "si estende"),
                El("Pippo", "corre"),
                El("Lilli", "vola")
            }));

        var lilli = text.IndexOf("Lilli (", StringComparison.Ordinal);
        var pippo = text.IndexOf("Pippo (", StringComparison.Ordinal);
        var garden = text.IndexOf("Giardino (", StringComparison.Ordinal);
        Assert.True(lilli < pippo && pippo < garden);
    }

    [Fact]
    public void Compose_OrderFollowsPresent_NotTheOrderOfTheElementsInTheResponse()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null,
            new[] { "Pippo", "Lilli" },
            new[] { El("Lilli", "vola"), El("Pippo", "corre") }));

        Assert.True(text.IndexOf("Pippo (", StringComparison.Ordinal) < text.IndexOf("Lilli (", StringComparison.Ordinal));
    }

    [Fact]
    public void Compose_OnlyTheFirstPresentSubjectGetsADepth_OthersGetNone()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot,
            new[] { "Lilli", "Pippo", "Giardino" },
            new[] { El("Lilli", "stringe Pippo tra le ali"), El("Pippo", "abbraccia Lilli"), El("Giardino", "si estende") }));

        Assert.Equal(1, Count(text, "in primo piano"));
        Assert.Contains("Lilli (piccolo piccione, piume grigio-perla) in primo piano, stringe Pippo tra le ali.", text);
        Assert.Contains("Pippo (coniglietto, pelo crema): abbraccia Lilli.", text);
        Assert.DoesNotContain("sullo sfondo", text);
        Assert.DoesNotContain("a metà distanza", text);
    }

    [Theory]
    [InlineData("veduta d'insieme")]
    [InlineData("VEDUTA D’INSIEME")]
    public void Compose_InAnOverviewShot_NoSubjectGetsADepth(string distance)
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            SceneShot.FromModel(distance, "dall'alto", "frontale"),
            new[] { "Lilli", "Pippo" },
            new[] { El("Lilli", "vola"), El("Pippo", "corre") }));

        Assert.DoesNotContain("in primo piano", text);
        Assert.Contains("Lilli (piccolo piccione, piume grigio-perla): vola.", text);
        Assert.Contains("Pippo (coniglietto, pelo crema): corre.", text);
    }

    [Fact]
    public void Compose_WithoutAShot_TheFirstPresentSubjectStillGetsTheForeground()
    {
        var text = SceneDirectionComposer.Compose(
            Cast, Scene(null, new[] { "Pippo", "Lilli" }, new[] { El("Pippo", "salta"), El("Lilli", "osserva") }));

        Assert.Equal(
            "Pippo (coniglietto, pelo crema) in primo piano, salta. Lilli (piccolo piccione, piume grigio-perla): osserva.",
            text);
    }

    [Fact]
    public void Compose_PresentSubjectWithoutAnElement_StillGetsItsNameAndTraits_InItsPlaceInPresent()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot,
            new[] { "Lilli", "Pippo", "Giardino" },
            new[] { El("Lilli", "vola"), El("Giardino", "si estende") }));

        Assert.Equal(
            "Piano medio, livello degli occhi, frontale. " +
            "Lilli (piccolo piccione, piume grigio-perla) in primo piano, vola. " +
            "Pippo (coniglietto, pelo crema). " +
            "Giardino (aiuole fiorite, vialetto di ghiaia): si estende.",
            text);
    }

    // ---- Lato: non esiste più ----

    [Fact]
    public void Side_NoLongerExists_InTheElementsOrTheVocabulary()
    {
        Assert.Null(typeof(SceneElement).GetProperty("Side"));
        Assert.Null(typeof(SceneDirectionVocabulary).GetField("Sides"));
        Assert.Null(typeof(SceneElement).GetProperty("Depth"));
        Assert.Equal(2, typeof(SceneElement).GetProperties().Length); // soggetto, testo
    }

    [Fact]
    public void Compose_NeverWritesAnySideWords_UnlessTheModelPutThemInTheText()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot,
            new[] { "Lilli", "Pippo" },
            new[] { El("Lilli", "vola"), El("Pippo", "corre") },
            "Prato"));

        Assert.DoesNotContain("a sinistra", text);
        Assert.DoesNotContain("a destra", text);
        Assert.DoesNotContain("al centro", text);
    }

    // ---- Evento: pianificazione, non testo ----

    [Fact]
    public void Compose_DoesNotWriteTheEvent_WhenSubjectsAreDescribed()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot, new[] { "Lilli" }, new[] { El("Lilli", "vola") },
            "Prato", sceneEvent: "EVENTO-DA-NON-SCRIVERE"));

        Assert.DoesNotContain("EVENTO-DA-NON-SCRIVERE", text);
    }

    [Fact]
    public void Compose_WithoutAnySubject_FallsBackToTheEvent()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            MediumShot, Array.Empty<string>(), null, "Prato", sceneEvent: "Il sole tramonta sul prato"));

        Assert.Equal("Piano medio, livello degli occhi, frontale. Il sole tramonta sul prato. Prato.", text);
    }

    [Fact]
    public void Compose_WithoutCast_FallsBackToTheEventAndSetting()
    {
        var text = SceneDirectionComposer.Compose(null, Scene(
            MediumShot, new[] { "Chiunque" }, new[] { El("Chiunque", "x") }, "Officina",
            sceneEvent: "il rullo spinge il foglio"));

        Assert.Equal("Piano medio, livello degli occhi, frontale. Il rullo spinge il foglio. Officina.", text);
    }

    // ---- Robustezza ----

    [Fact]
    public void Compose_UnknownOrNotPresentSubjects_AreDiscarded()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null,
            new[] { "Lilli", "Sconosciuto" },
            new[]
            {
                El("Sconosciuto", "SCARTATO-1"),
                El("Pippo", "SCARTATO-2"), // nel cast ma non presente
                El("Lilli", "vola")
            }));

        Assert.Equal("Lilli (piccolo piccione, piume grigio-perla) in primo piano, vola.", text);
    }

    [Fact]
    public void Compose_DuplicateElementsForTheSameSubject_KeepTheFirst()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null, new[] { "Lilli", "lilli" },
            new[] { El("Lilli", "prima"), El("LILLI", "seconda") }));

        Assert.Equal("Lilli (piccolo piccione, piume grigio-perla) in primo piano, prima.", text);
    }

    [Fact]
    public void Compose_SubjectNamesAreCaseInsensitive_AndWrittenAsInTheCast()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null, new[] { "  lilli " }, new[] { El("LILLI", "vola") }));

        Assert.StartsWith("Lilli (", text);
        Assert.Contains("in primo piano, vola", text);
    }

    [Fact]
    public void Compose_ShotWithInvalidValues_KeepsOnlyTheValidOnes()
    {
        var shot = SceneShot.FromModel("campo lungo", "inventato", "alle spalle");

        var text = SceneDirectionComposer.Compose(Cast, Scene(shot, new[] { "Lilli" }));

        Assert.StartsWith("Campo lungo, alle spalle.", text);
        Assert.Null(shot.Key); // incompleta: non conta per le inquadrature ripetute
    }

    [Fact]
    public void Compose_EmptyScene_IsEmptyText_AndIsEmptyIsTrue()
    {
        var empty = new DirectedScene("", null, Array.Empty<string>(), Array.Empty<SceneElement>(), "");

        Assert.True(empty.IsEmpty);
        Assert.Equal(string.Empty, SceneDirectionComposer.Compose(Cast, empty));
    }

    [Fact]
    public void Compose_CastWithBlankNamesOrNoTraits_IsHandledSafely()
    {
        var cast = new CastMember[] { new(" ", new[] { "x" }), new("Vuoto", Array.Empty<string>()), Lilli };

        var text = SceneDirectionComposer.Compose(cast, Scene(
            null, new[] { "Vuoto", "Lilli" },
            new[] { El("Vuoto", "attende") }));

        Assert.Equal(
            "Vuoto in primo piano, attende. Lilli (piccolo piccione, piume grigio-perla).",
            text);
    }

    [Fact]
    public void Compose_DuplicateSentencesAreRemoved_IgnoringCase()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(null, Array.Empty<string>(), null, "il sole tramonta", "Il sole tramonta"));

        Assert.Equal("Il sole tramonta.", text);
    }

    [Fact]
    public void Compose_SimilarButDistinctSentences_AreNeverRemoved()
    {
        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null,
            new[] { "Lilli", "Pippo" },
            new[]
            {
                El("Lilli", "guarda verso Pippo, che guarda verso il fiore"),
                El("Pippo", "guarda verso Lilli, che guarda verso il fiore")
            }));

        Assert.Contains("Lilli (", text);
        Assert.Contains("Pippo (", text);
    }

    [Fact]
    public void Compose_NeverTruncates_AndTextFollowsTheModel()
    {
        var longText = string.Join(" ", Enumerable.Range(1, 600).Select(i => $"gesto{i}"));

        var text = SceneDirectionComposer.Compose(Cast, Scene(
            null, new[] { "Lilli" }, new[] { El("Lilli", longText) }));

        Assert.True(text.Length > 2000);
        Assert.Contains("gesto600", text);
    }

    [Fact]
    public void Compose_WorksWithNonLatinNamesAndTextAndRegexCharacters()
    {
        var cast = new CastMember[] { new("東京 (駅)", new[] { "赤い屋根", "古い" }), new("A+B", new[] { "x" }) };

        var text = SceneDirectionComposer.Compose(cast, Scene(
            null, new[] { "A+B", "東京 (駅)" },
            new[]
            {
                El("東京 (駅)", "静かに立つ"),
                El("A+B", "ruota")
            }));

        Assert.Equal(
            "A+B (x) in primo piano, ruota. 東京 (駅) (赤い屋根, 古い): 静かに立つ.",
            text);
    }

    [Fact]
    public void ComposeAll_ComposesEveryScene_AndIsDeterministic()
    {
        var scenes = new[]
        {
            Scene(MediumShot, new[] { "Lilli" }, new[] { El("Lilli", "vola") }),
            Scene(null, Array.Empty<string>(), null, "Prato", "Solo evento")
        };

        var first = SceneDirectionComposer.ComposeAll(Cast, scenes);
        var second = SceneDirectionComposer.ComposeAll(Cast, scenes);

        Assert.Equal(2, first.Count);
        Assert.Equal(first, second);
        Assert.Equal("Solo evento. Prato.", first[1]);
    }

    // ---- Vocabolario e controlli ----

    [Fact]
    public void Vocabulary_HasTheAgreedClosedSets()
    {
        Assert.Equal(5, SceneDirectionVocabulary.Distances.Count);
        Assert.Equal(4, SceneDirectionVocabulary.Angles.Count);
        Assert.Equal(3, SceneDirectionVocabulary.Orientations.Count);
        Assert.Null(typeof(SceneDirectionVocabulary).GetField("Depths"));
        Assert.Equal("in primo piano", SceneDirectionVocabulary.Foreground);
        Assert.Equal("veduta d'insieme", SceneDirectionVocabulary.Overview);
    }

    [Theory]
    [InlineData("veduta d’insieme", "veduta d'insieme")] // apostrofo tipografico
    [InlineData("  PIANO   MEDIO ", "piano medio")]
    [InlineData("zoom", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Vocabulary_Match_IsTolerantButClosed(string? value, string? expected)
        => Assert.Equal(expected, SceneDirectionVocabulary.Match(SceneDirectionVocabulary.Distances, value));

    [Fact]
    public void AbsentCastMentions_FindsWholeWordsOfNonPresentMembersInTheGivenTexts()
    {
        var found = SceneDirectionChecks.AbsentCastMentions(
            Cast, new[] { "Lilli" }, new string?[] { "guarda verso pippo", "e verso il Giardino.", null });

        Assert.Equal(new[] { "Pippo", "Giardino" }, found);
    }

    [Theory]
    [InlineData("Giardino", "Un Giardino fiorito", "")]       // il nome è già nella narrazione
    [InlineData("Giardino", "", "giardino")]                    // o nel luogo (confronto senza maiuscole)
    [InlineData("Giardino", "Lilli vola.", "Giardino. ")]       // o nell'evento/luogo
    public void AbsentCastMentions_IgnoresANameAlreadyInTheSceneTexts(string name, string sceneText, string location)
    {
        var cast = new[] { Lilli, new CastMember(name, new[] { "x" }) };

        var found = SceneDirectionChecks.AbsentCastMentions(
            cast, new[] { "Lilli" }, new string?[] { "Lilli guarda il giardino" }, new string?[] { sceneText, null, location });

        Assert.Empty(found);
    }

    [Fact]
    public void AbsentCastMentions_StillReportsANameThatTheSceneTextsDoNotContain()
    {
        var found = SceneDirectionChecks.AbsentCastMentions(
            Cast, new[] { "Lilli" }, new string?[] { "guarda Pippo" }, new string?[] { "Lilli vola nel Giardino", "Evento", "Prato" });

        Assert.Equal(new[] { "Pippo" }, found);
    }

    [Fact]
    public void AbsentCastMentions_SceneTextsUseWholeWordsOnly()
    {
        // "Giardinaggio" nella narrazione non è la parola "Giardino": il nome resta segnalato.
        var found = SceneDirectionChecks.AbsentCastMentions(
            Cast, new[] { "Lilli" }, new string?[] { "guarda il giardino" }, new string?[] { "Un corso di Giardinaggio" });

        Assert.Equal(new[] { "Giardino" }, found);
    }

    [Fact]
    public void AbsentCastMentions_IgnoresPresentMembersPartialWordsAndEmptyInput()
    {
        Assert.Empty(SceneDirectionChecks.AbsentCastMentions(Cast, new[] { "Lilli" }, new string?[] { "Lilli saluta" }));
        Assert.Empty(SceneDirectionChecks.AbsentCastMentions(Cast, new[] { "Lilli" }, new string?[] { "Pippolo e Giardinaggio" }));
        Assert.Empty(SceneDirectionChecks.AbsentCastMentions(Cast, Array.Empty<string>(), Array.Empty<string?>()));
        Assert.Empty(SceneDirectionChecks.AbsentCastMentions(null, new[] { "Lilli" }, new string?[] { "Pippo" }));
    }

    [Fact]
    public void RepeatsShot_OnlyWithThreeConsecutiveIdenticalCombinations()
    {
        Assert.False(SceneDirectionChecks.RepeatsShot(Array.Empty<string?>(), "a|b|c"));
        Assert.False(SceneDirectionChecks.RepeatsShot(new string?[] { "a|b|c" }, "a|b|c")); // due uguali: nessun problema
        Assert.True(SceneDirectionChecks.RepeatsShot(new string?[] { "a|b|c", "a|b|c" }, "a|b|c"));
        Assert.True(SceneDirectionChecks.RepeatsShot(new string?[] { "x|y|z", "a|b|c", "a|b|c" }, "a|b|c"));
        Assert.False(SceneDirectionChecks.RepeatsShot(new string?[] { "a|b|c", "x|y|z" }, "a|b|c"));
        Assert.False(SceneDirectionChecks.RepeatsShot(new string?[] { "a|b|c", "a|b|c" }, null)); // incompleta
        Assert.False(SceneDirectionChecks.RepeatsShot(new string?[] { null, null }, "a|b|c"));
    }

    [Fact]
    public void Limits_AreTheAgreedOnes()
    {
        Assert.Equal(2, SceneDirectionChecks.MaxCorrectionsPerScript);
        Assert.Equal(3, SceneDirectionChecks.RepeatedShotLimit);
        Assert.Equal(1, SceneDirectionChecks.MaxRepeatedShotCorrectionsPerScript);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
