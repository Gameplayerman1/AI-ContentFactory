using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

/// <summary>
/// Prompt di generazione dello script: fase 1 (storia, cast, evento di ogni scena) e fase 2 (regia di una scena).
/// Brevi, decisivi e generici.
/// </summary>
public class ScriptPromptBuilderDirectionTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Channel NewChannel(string niche = "Tecnologia", string tone = "ironico")
    {
        var channel = new Channel("Canale", ChannelPlatform.TikTok, niche, tone, "it", Now);
        channel.SetEditorialContext("adulti", "frasi brevi", "politica", null, Now);
        return channel;
    }

    private static Idea NewIdea(string title = "Titolo idea") => new(1, title, "Descrizione", Now);

    private static ScriptPrompt Build(string niche = "Tecnologia", string tone = "ironico", string ideaTitle = "Titolo idea")
        => ScriptPromptBuilder.Build(
            NewChannel(niche, tone), NewIdea(ideaTitle), new GenerationFormat("F", 5, 8, 3, 10, 60, 3, "", Now));

    private static readonly CastMember[] Cast =
    {
        new("Lilli", new[] { "piccolo piccione", "piume grigio-perla" }),
        new("Giardino", new[] { "aiuole fiorite", "vialetto di ghiaia." })
    };

    private static SceneDesignRequest Request(
        int number = 2, int total = 5, string[]? present = null, string? location = "Il giardino",
        string? previousShot = "piano medio, livello degli occhi, frontale", string? previousLocation = "La piazza",
        string? next = "Lilli atterra", string[]? absent = null, string? repeated = null)
        => new(number, total, "La voce racconta", "Lilli vola sopra il Giardino", present ?? new[] { "Lilli" }, location,
            previousShot, previousLocation, next, absent, repeated);

    private static ScriptPrompt BuildScene(
        string niche = "Tecnologia", string tone = "ironico", string ideaTitle = "Titolo idea",
        IReadOnlyList<CastMember>? cast = null, SceneDesignRequest? scene = null)
        => ScriptPromptBuilder.BuildScene(NewChannel(niche, tone), NewIdea(ideaTitle), cast ?? Cast, scene ?? Request());

    private static string DirectionSection(string user)
        => user[user.IndexOf("REGIA VISIVA", StringComparison.Ordinal)..];

    private static string SceneDirectionSection(string user)
        => user[user.IndexOf("REGIA DELLA SCENA", StringComparison.Ordinal)..];

    // ---- Fase 1: storia ----

    [Fact]
    public void Build_SystemPrompt_AsksForScreenwriterAndVisualDirector()
    {
        var system = Build().System;

        Assert.Contains("sceneggiatore", system);
        Assert.Contains("regista visivo", system);
        Assert.Contains("JSON", system);
    }

    [Fact]
    public void Build_StoryPrompt_DescribesTheCastAndTheEventOfEachScene()
    {
        var user = Build().User;

        Assert.Contains("REGIA VISIVA", user);
        foreach (var field in new[] { "\"cast\"", "\"name\"", "\"identifyingTraits\"", "\"event\"" })
        {
            Assert.Contains(field, user);
        }
    }

    [Fact]
    public void Build_StoryPrompt_DoesNotAskForTheSceneDirectionOrTheRemovedFields()
    {
        var user = Build().User;

        foreach (var absent in new[]
                 {
                     "\"shot\"", "\"composition\"", "\"setting\"", "\"appearance\"", "\"staging\"", "\"placement\"",
                     "\"pose\"", "\"action\"", "\"interactions\"", "\"details\""
                 })
        {
            Assert.DoesNotContain(absent, user);
        }
    }

    [Fact]
    public void Build_StoryPrompt_ExtendsTheCastToPlacesAndObjects()
    {
        var user = Build().User;

        Assert.Contains("soggetti, gli oggetti e i luoghi ricorrenti o centrali", user);
        Assert.Contains("sempre lo stesso", user);
    }

    [Fact]
    public void Build_StoryPrompt_AsksForTwoToFourStableVisualTraitsPerElement()
    {
        var user = Build().User;

        Assert.Contains("da 2 a 4", user);
        Assert.Contains("permanenti e concreti", user);
        Assert.Contains("utili a riconoscere il soggetto nelle immagini", user);
        Assert.Contains("Niente categorie generiche", user);
        Assert.Contains("niente azioni o comportamenti", user);
        Assert.Contains("niente stati momentanei", user);
        Assert.Contains("niente caratteristiche che cambiano da una scena all'altra", user);
        Assert.Contains("valgono per tutte le scene e non cambiano", user);
        Assert.DoesNotContain("Il primo dice che cosa è", user);
    }

    [Fact]
    public void Build_StoryPrompt_TiesTheEventToTheNarrationOfTheSameScene()
    {
        var section = DirectionSection(Build().User);

        Assert.Contains("fedele alla narrazione di questa stessa scena", section);
        Assert.Contains("riassunto o un'idea astratta, scegli l'immagine concreta", section);
        Assert.Contains("non anticipare né ripetere gli eventi di altre scene", section);
        Assert.Contains("ogni scena mostra un cambiamento visibile", section);
        Assert.Contains("Non inventare elementi", section);
    }

    [Fact]
    public void Build_StoryPrompt_EventStaysFaithfulToTheNarration()
    {
        var section = DirectionSection(Build().User);

        Assert.Contains("stessi soggetti, stesse azioni e stessi esiti", section);
        Assert.Contains("Non sostituire un'azione con un'altra", section);
        Assert.Contains("non omettere un esito importante", section);
        Assert.Contains("non cambiare il significato", section);
        Assert.Contains("Non aggiungere gesti, espressioni, oggetti o luoghi che la narrazione non cita", section);
        Assert.Contains("Solo se la narrazione è un riassunto o un'idea astratta", section);
        Assert.Contains("senza alterarne il significato", section);
    }

    [Fact]
    public void Build_StoryPrompt_IsSmall()
    {
        var user = Build().User;

        // Il limite superiore tiene conto delle regole di fedeltà dell'evento e dell'ordine di present.
        Assert.InRange(DirectionSection(user).Length, 600, 2400);
        Assert.True(user.Length < 3600, $"prompt utente di {user.Length} caratteri");
    }

    [Fact]
    public void Build_StoryPrompt_KeepsSectionOrderAndEditorialContext()
    {
        var user = Build(niche: "Cucina", tone: "pacato").User;

        var editorial = user.IndexOf("CONTESTO EDITORIALE", StringComparison.Ordinal);
        var format = user.IndexOf("VINCOLI DI FORMATO", StringComparison.Ordinal);
        var direction = user.IndexOf("REGIA VISIVA", StringComparison.Ordinal);

        Assert.True(editorial >= 0 && editorial < format && format < direction);
        Assert.Contains("Nicchia: Cucina", user);
        Assert.Contains("Tono: pacato", user);
        Assert.Contains("Argomenti da evitare: politica", user);
        Assert.Contains("Titolo: Titolo idea", user);
    }

    // ---- Fase 1: present e location ----

    [Fact]
    public void Build_StoryPrompt_AsksForPresentSubjectsAndLocationPerScene()
    {
        var section = DirectionSection(Build().User);

        Assert.Contains("\"present\"", section);
        Assert.Contains("\"location\"", section);
        Assert.Contains("nomi esatti dei soggetti del cast che si vedono in questa scena", section);
        Assert.Contains("uguale per scene nello stesso luogo", section);
    }

    [Fact]
    public void Build_StoryPrompt_PresentListsTheCentralSubjectsOfTheSceneFirst_NotTheStoryProtagonist()
    {
        var section = DirectionSection(Build().User);

        Assert.Contains("Elenca per primi i soggetti centrali nell'evento di questa scena", section);
        Assert.Contains("chi compie o subisce l'azione", section);
        Assert.Contains("non necessariamente il protagonista della storia", section);
    }

    // ---- Fase 2: regia di una scena ----

    [Fact]
    public void BuildScene_SystemPrompt_AsksForVisualDirectorAndJson()
    {
        var system = BuildScene().System;

        Assert.Contains("regista visivo", system);
        Assert.Contains("singola scena", system);
        Assert.Contains("JSON", system);
    }

    [Fact]
    public void BuildScene_AsksForShotElementsAndSetting_NotTheOldFields()
    {
        var user = BuildScene().User;

        foreach (var field in new[] { "\"shot\"", "\"elements\"", "\"setting\"", "\"distance\"", "\"angle\"", "\"orientation\"", "\"text\"" })
        {
            Assert.Contains(field, user);
        }

        foreach (var absent in new[] { "\"side\"", "\"composition\"", "\"cast\"", "\"event\"", "\"identifyingTraits\"", "\"staging\"", "\"pose\"" })
        {
            Assert.DoesNotContain(absent, user);
        }
    }

    [Fact]
    public void BuildScene_ShowsOnlyThePresentNames_NeverTheTraits()
    {
        var user = BuildScene(scene: Request(present: new[] { "Lilli" })).User;

        Assert.Contains("Soggetti presenti", user);
        Assert.Contains("- Lilli", user);
        Assert.DoesNotContain("piccolo piccione", user);
        Assert.DoesNotContain("piume grigio-perla", user);
        Assert.DoesNotContain("aiuole fiorite", user);
        Assert.DoesNotContain("CAST", user);
        Assert.DoesNotContain("Non visibili", user);
        Assert.DoesNotContain("non nominarli", user);
    }

    [Fact]
    public void BuildScene_NoPresentSubjects_SaysSo_WithoutListingTheAbsentCast()
    {
        var user = BuildScene(scene: Request(present: Array.Empty<string>())).User;

        Assert.Contains("Soggetti presenti: nessuno.", user);
        Assert.DoesNotContain("Non visibili", user);
        Assert.DoesNotContain("- Lilli", user);
    }

    [Fact]
    public void BuildScene_NeverListsNonVisibleSubjects_InAnyCase()
    {
        foreach (var present in new[] { new[] { "Lilli" }, Array.Empty<string>(), new[] { "Lilli", "Giardino" } })
        {
            var user = BuildScene(scene: Request(present: present)).User.ToLowerInvariant();

            Assert.DoesNotContain("non visibil", user);
            Assert.DoesNotContain("non nominarli", user);
        }
    }

    [Fact]
    public void BuildScene_EmptyCast_DoesNotFail_AndBlankNamesAreIgnored()
    {
        var user = BuildScene(cast: new CastMember[] { new(" ", new[] { "x" }) }, scene: Request(present: Array.Empty<string>())).User;

        Assert.DoesNotContain("Non visibili", user);
        Assert.DoesNotContain("- : x", user);
    }

    [Fact]
    public void BuildScene_CarriesTheSceneLocationNeighboursAndTheEditorialContext()
    {
        var user = BuildScene(niche: "Cucina", tone: "pacato").User;

        Assert.Contains("SCENA 2 DI 5", user);
        Assert.Contains("Narrazione: La voce racconta", user);
        Assert.Contains("Evento da mostrare: Lilli vola sopra il Giardino", user);
        Assert.Contains("Luogo: Il giardino", user);
        Assert.Contains("Evento della scena successiva: Lilli atterra", user);
        Assert.Contains("Nicchia: Cucina", user);
        Assert.Contains("Tono: pacato", user);
        Assert.Contains("Argomenti da evitare: politica", user);
    }

    [Fact]
    public void BuildScene_PreviousScene_IsOnlyTheShotCombinationAndTheLocationName()
    {
        var user = BuildScene().User;

        Assert.Contains("Scena precedente: inquadratura \"piano medio, livello degli occhi, frontale\"; luogo \"La piazza\".", user);
        Assert.DoesNotContain("ambiente \"", user); // il testo dell'ambiente precedente non viaggia più
    }

    [Fact]
    public void BuildScene_FirstAndLastScene_OmitTheMissingNeighbours()
    {
        var first = BuildScene(scene: Request(1, 3, previousShot: null, previousLocation: null, next: "Prossimo")).User;
        var last = BuildScene(scene: Request(3, 3, next: null)).User;

        Assert.DoesNotContain("Scena precedente", first);
        Assert.Contains("Evento della scena successiva: Prossimo", first);
        Assert.Contains("Scena precedente", last);
        Assert.DoesNotContain("Evento della scena successiva", last);
    }

    [Fact]
    public void BuildScene_MissingLocation_OmitsTheLocationLine()
    {
        Assert.DoesNotContain("Luogo:", BuildScene(scene: Request(location: " ")).User);
    }

    [Fact]
    public void BuildScene_ExplainsTheClosedShotChoicesAndTiesThemToTheEvent()
    {
        var section = SceneDirectionSection(BuildScene().User);

        Assert.Contains("dettaglio = una parte o un oggetto", section);
        Assert.Contains("veduta d'insieme = domina l'ambiente", section);
        Assert.Contains("Scegli l'inquadratura in base all'evento", section);
        Assert.Contains("cambia inquadratura solo se l'evento lo richiede", section);
    }

    [Fact]
    public void BuildScene_ElementsDescribeActionOnly_AndDoNotMentionSide()
    {
        var section = SceneDirectionSection(BuildScene().User);

        Assert.Contains("orientamento, posa, gesto e bersaglio", section);
        Assert.Contains("senza indicare a che distanza dallo spettatore si trova", section);
        Assert.Contains("senza descrivere i tratti del soggetto", section);
        Assert.Contains("non nominare soggetti non presenti", section);
        Assert.DoesNotContain("side", section);
        Assert.DoesNotContain("posizione laterale", section);
    }

    [Fact]
    public void BuildScene_NarrationIsTheAuthoritativeSource_OverTheEvent()
    {
        var section = SceneDirectionSection(BuildScene().User);

        Assert.Contains("La narrazione è la fonte autorevole", section);
        Assert.Contains("l'evento ne è la traduzione visiva", section);
        Assert.Contains("Se l'evento è incompleto o in conflitto con la narrazione, prevale la narrazione", section);
    }

    [Fact]
    public void BuildScene_SettingIsLimitedToPlaceEnvironmentAndFixedObjects()
    {
        var section = SceneDirectionSection(BuildScene().User);

        Assert.Contains("esclusivamente il luogo, l'ambiente e gli oggetti fissi pertinenti alla scena", section);
        Assert.Contains("al massimo due frasi", section);
        Assert.Contains("Nessuna azione", section);
        Assert.Contains("nessuna descrizione dei personaggi o dei soggetti già descritti negli elementi", section);
        Assert.Contains("nessuna informazione su ciò che non è presente", section);
        Assert.Contains("non ripetere ciò che dicono gli elementi", section);
    }

    [Fact]
    public void BuildScene_ElementsHaveOnlySubjectAndText_NoDepthIsRequestedFromTheModel()
    {
        var section = SceneDirectionSection(BuildScene().User);

        Assert.Contains("nello stesso ordine in cui sono elencati", section);
        Assert.DoesNotContain("depth", section);
        Assert.DoesNotContain("prominente", section);
        Assert.DoesNotContain("stesso piano", section);
        Assert.DoesNotContain("sempre in primo piano", section);
    }

    [Fact]
    public void BuildScene_WithoutCorrection_HasNoCorrectionSection()
    {
        Assert.DoesNotContain("CORREZIONE", BuildScene().User);
    }

    [Fact]
    public void BuildScene_Correction_NamesOnlyTheAnomalies()
    {
        var absent = BuildScene(scene: Request(absent: new[] { "Giardino" })).User;
        var repeated = BuildScene(scene: Request(repeated: "campo lungo, dall'alto, laterale")).User;

        Assert.Contains("CORREZIONE", absent);
        Assert.Contains("cita Giardino, che non è visibile in questa scena", absent);
        Assert.DoesNotContain("già stata usata", absent);

        Assert.Contains("l'inquadratura \"campo lungo, dall'alto, laterale\" è già stata usata dalle due scene precedenti", repeated);
        Assert.Contains("Di questa risposta verrà usata solo l'inquadratura", repeated);
        Assert.DoesNotContain("non è visibile", repeated);
    }

    [Fact]
    public void BuildScene_IsSmall()
    {
        var user = BuildScene().User;

        // Il limite superiore tiene conto delle regole su narrazione, ambiente e prominenza dei soggetti.
        Assert.InRange(SceneDirectionSection(user).Length, 600, 3300);
        Assert.True(user.Length < 4200, $"prompt di scena di {user.Length} caratteri");
    }
    // ---- Genericità ----

    private static readonly string[] ForbiddenWords =
    {
        "fiab", "bambin", "animal", "antropomorf", "youtube", "tiktok", "shorts", "volpe", "fiume", " mare ", "foce",
        "favola", "tartaruga", "uccell"
    };

    [Fact]
    public void Build_DirectionSections_HaveNoContentTypeSpecificRules()
    {
        var story = DirectionSection(Build().User).ToLowerInvariant();
        var scene = SceneDirectionSection(BuildScene().User).ToLowerInvariant();

        foreach (var word in ForbiddenWords)
        {
            Assert.DoesNotContain(word, story);
            Assert.DoesNotContain(word, scene);
        }
    }

    [Theory]
    [InlineData("Tecnologia", "ironico")]
    [InlineData("Fiabe per bambini", "dolce")]
    [InlineData("Prodotti industriali", "tecnico")]
    [InlineData("Paesaggi e viaggi", "poetico")]
    public void Build_DirectionSections_AreIdenticalForAnyChannelAndIdea(string niche, string tone)
    {
        var storyReference = DirectionSection(Build("Tecnologia", "ironico", "Una idea").User);
        var sceneReference = SceneDirectionSection(BuildScene("Tecnologia", "ironico", "Una idea").User);

        Assert.Equal(storyReference, DirectionSection(Build(niche, tone, "Un'altra idea diversa").User));
        Assert.Equal(sceneReference, SceneDirectionSection(BuildScene(niche, tone, "Un'altra idea diversa").User));
    }

    [Fact]
    public void BuildScene_IsPureAndDeterministic()
    {
        Assert.Equal(BuildScene().User, BuildScene().User);
        Assert.Equal(BuildScene().System, BuildScene().System);
    }
}
