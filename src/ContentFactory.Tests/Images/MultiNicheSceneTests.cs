using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Images;

/// <summary>
/// Dimostra che l'architettura v4 è generica: la stessa pipeline (traduttore → file → builder) compone prompt corretti
/// per contenuti di nicchie molto diverse, senza alcuna regola specifica. Le risposte del modello sono simulate.
/// </summary>
public class MultiNicheSceneTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static readonly VisualSnapshot Profile =
        new("Profilo", "clean illustration", "flat shading", "muted palette", "soft light", "blurry");

    private static SceneSubjectSpec Act(string id, string action = "", string position = "") => new(id, action, position);

    // Esegue traduttore (con risposta simulata), costruzione del file e builder, come fa la pipeline reale.
    private static async Task<(SceneTranslationFile File, IReadOnlyList<ImagePrompt> Prompts)> RunAsync(
        string modelResponse, params string[] descriptions)
    {
        var inputs = descriptions.Select((d, i) => new SceneDescriptionInput(i + 1, d)).ToList();
        var translation = await new SceneDescriptionTranslator(new FakeTextGenerator { Response = modelResponse })
            .TranslateAsync(inputs);

        var file = new SceneTranslationFile(
            SceneTranslationFile.CurrentVersion, SceneDescriptionTranslationPrompt.Version, 1,
            SceneTranslationFingerprint.Compute(inputs), Now, translation.Subjects,
            inputs.Select(s =>
            {
                var t = translation.Scenes.First(x => x.Order == s.Order);
                return new SceneTranslationEntry(
                    s.Order, SceneTranslationFingerprint.DescriptionHash(s.Description),
                    t.Framing, t.Subjects, t.Groups, t.Objects, t.Interactions, t.Environment, t.Palette, t.Lighting,
                    t.Avoid);
            }).ToList());

        Assert.True(SceneTranslationFingerprint.IsReusable(file, 1, inputs));

        var prompts = inputs
            .Select(s => ImagePromptBuilder.Build(file.ImageContentFor(s.Order)!, Profile, null, "blurry"))
            .ToList();

        return (file, prompts);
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

    [Fact]
    public async Task Device_And_Person()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a wooden desk", new[] { Act("d1", "lying flat"), Act("m1", "looking down") },
                        "close-up on the desk",
                        Palette: new EvidenceSpec("black and white tones", "toni in bianco e nero")),
                    new SceneSpec(2, "an empty room")
                },
                new SubjectSpec("d1", "Pocket", "handheld device", "rounded metal case", "small round screen", "red strap"),
                new SubjectSpec("m1", "Marta", "woman", "short curly hair", "yellow raincoat", "round glasses")),
            "Il dispositivo Pocket è sulla scrivania, Marta lo guarda, in toni in bianco e nero.", "Una stanza vuota.");

        Assert.Equal(
            "close-up on the desk, handheld device, rounded metal case, small round screen, red strap, lying flat. " +
            "woman, short curly hair, yellow raincoat, round glasses, looking down, a wooden desk, " +
            "black and white tones, soft light, clean illustration, flat shading",
            prompts[0].Positive);
        Assert.Equal("an empty room, muted palette, soft light, clean illustration, flat shading", prompts[1].Positive);
    }

    [Fact]
    public async Task TwoVehicles_AreKeptDistinct_BoundToTheirOwnActions_AndTheirInteractionIsWrittenOnce()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a mountain road",
                        new[] { Act("r1", "overtaking", "on the left"), Act("b1", "driving behind") },
                        "two vehicles one behind the other",
                        Interactions: new[] { new InteractionSpec("r1", new[] { "b1" }, "{r1} overtakes {b1}") })
                },
                new SubjectSpec("r1", "Rosso", "sports car", "red body", "white racing stripe", "low roof"),
                new SubjectSpec("b1", "Blu", "pickup truck", "blue body", "open cargo bed", "tall tires")),
            "L'auto rossa supera il pick-up blu su una strada di montagna.");

        var text = prompts[0].SceneText!;
        var units = text.Split(". ");

        Assert.Contains("red body", units[0]);
        Assert.Contains("overtaking", units[0]);
        Assert.DoesNotContain("blue", units[0]);
        Assert.Contains("blue body", units[1]);
        Assert.Contains("driving behind", units[1]);
        Assert.DoesNotContain("red", units[1]);

        // La relazione compare una sola volta, con le categorie e senza ripetere gli aspetti fisici.
        Assert.Equal(1, CountOf(text, "sports car overtakes pickup truck"));
        Assert.Equal(1, CountOf(text, "red body"));
        Assert.Equal(1, CountOf(text, "blue body"));
    }

    [Fact]
    public async Task HistoricalPerson_And_Building_WithExplicitLightingAndPalette()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a stone cathedral with a rose window",
                        new[] { Act("l1", "standing", "in front of the entrance") },
                        Palette: new EvidenceSpec("grey stone walls", "pietra grigia"),
                        Lighting: new EvidenceSpec("golden hour light", "luce dorata del tramonto"))
                },
                new SubjectSpec("l1", "Leonardo", "elderly man", "long white beard", "red cap", "brown cloak")),
            "Leonardo davanti alla cattedrale di pietra grigia, alla luce dorata del tramonto.");

        Assert.Contains("grey stone walls, golden hour light", prompts[0].Positive);
        Assert.DoesNotContain("soft light", prompts[0].Positive); // la luce della scena sostituisce quella del profilo
        Assert.DoesNotContain("muted palette", prompts[0].Positive);
    }

    [Fact]
    public async Task CookingPerson_And_Dish_KeepColorsBoundToTheirOwnTraits()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a steel kitchen counter",
                        new[] { Act("c1", "preparing a meal") },
                        Objects: new[] { new ObjectSpec("o1", "plate", new[] { "white ceramic", "red tomato sauce", "green basil leaf" }) },
                        Interactions: new[] { new InteractionSpec("c1", new[] { "o1" }, "{c1} sets down {o1}") })
                },
                new SubjectSpec("c1", "Chef", "chef", "tall white hat", "blue apron", "thin mustache")),
            "Lo chef appoggia un piatto bianco con salsa di pomodoro rossa e una foglia di basilico verde.");

        var text = prompts[0].SceneText!;

        // I colori restano dentro i tratti di chi li possiede: nessuna lista generica di colori.
        Assert.Contains("chef, tall white hat, blue apron, thin mustache, preparing a meal", text);
        Assert.Contains("plate, white ceramic, red tomato sauce, green basil leaf", text);
        Assert.Equal(1, CountOf(text, "chef sets down plate"));
    }

    [Fact]
    public async Task Group_WithoutIndividualIdentification_StaysAGroupAndIsNotEnvironment()
    {
        var (file, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a city street",
                        Groups: new[] { new GroupSpec("g1", "pedestrians", "many", new[] { "dark coats" }, Action: "walking") })
                }),
            "Una folla di passanti per la strada.");

        Assert.Empty(file.Subjects);
        Assert.Equal("pedestrians", Assert.Single(file.SceneFor(1)!.Groups).Ref);
        Assert.Equal(
            "many pedestrians, dark coats, walking, a city street, muted palette, soft light, clean illustration, flat shading",
            prompts[0].Positive);
    }

    [Fact]
    public async Task SceneWithoutSubjects_ProducesAPromptFromTheEnvironmentOnly()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(new[] { (1, "an empty beach at the edge of the sea") }),
            "Una spiaggia vuota sul bordo del mare.");

        Assert.Equal(
            "an empty beach at the edge of the sea, muted palette, soft light, clean illustration, flat shading",
            prompts[0].Positive);
    }

    [Fact]
    public async Task ManySubjects_UseShortFormsRefPlusTheFirstThreeTraits()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a workshop", new[] { Act("r1", "on the left"), Act("r2", "in the middle"), Act("d1", "on the right") })
                },
                new SubjectSpec("r1", "Alpha", "square robot", "square steel head", "red chest light", "two arms", "worn paint"),
                new SubjectSpec("r2", "Beta", "round robot", "round head", "green chest light", "four arms", "clean paint"),
                new SubjectSpec("d1", "Gamma", "drone", "four propellers", "yellow body", "camera on the front", "small size")),
            "Tre macchine nel laboratorio.");

        var text = prompts[0].SceneText!;

        Assert.Contains("square robot, square steel head, red chest light, two arms", text);
        Assert.Contains("round robot, round head, green chest light, four arms", text);
        Assert.Contains("drone, four propellers, yellow body, camera on the front", text);
        Assert.DoesNotContain("worn paint", text);
        Assert.DoesNotContain("clean paint", text);
        Assert.DoesNotContain("small size", text);
    }

    [Fact]
    public async Task ExplicitAbsences_GoToTheNegativePrompt_AndUngroundedOnesAreDropped()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a lake at dawn", Avoid: new[]
                    {
                        new AvoidSpec("boats", "senza barche"),
                        new AvoidSpec("people", "né persone"),
                        new AvoidSpec("cars", "senza auto") // non è nel testo originale: scartata
                    })
                }),
            "Un lago all'alba, senza barche né persone.");

        Assert.Equal("blurry, boats, people", prompts[0].Negative);
        Assert.DoesNotContain("boats", prompts[0].Positive);
    }

    [Fact]
    public async Task FairyTaleRegression_PinoAndBriciola_KeepTheirIdentifyingFeaturesAndColors()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "a meadow",
                        new[] { Act("s1", "standing", "on the left"), Act("s2", "sitting", "on the right") },
                        "two subjects side by side"),
                    new SceneSpec(2, "a garden", new[] { Act("s1", "pointing at the flowers") },
                        Palette: new EvidenceSpec("gray flowers", "fiori grigi"))
                },
                TranslationResponses.Pino, TranslationResponses.Briciola),
            "Pino e Briciola nel prato.", "Pino indica i fiori grigi del giardino.");

        // Ogni soggetto con la propria anatomia (becco, orecchie) e la propria azione, senza mescolanze.
        var first = prompts[0].SceneText!.Split(". ");
        Assert.Contains("peach beak", first[0]);
        Assert.Contains("standing", first[0]);
        Assert.DoesNotContain("ears", first[0]);
        Assert.Contains("long upright ears", first[1]);
        Assert.Contains("sitting", first[1]);
        Assert.DoesNotContain("beak", first[1]);

        // I fiori grigi restano la tavolozza della scena e sostituiscono quella del profilo.
        Assert.Contains("gray flowers", prompts[1].Positive);
        Assert.DoesNotContain("muted palette", prompts[1].Positive);
        Assert.DoesNotContain("pink", prompts[1].Positive);
    }

    [Fact]
    public async Task TheBuilderAddsNoNicheVocabularyOfItsOwn_AcrossAllNiches()
    {
        var (_, prompts) = await RunAsync(
            TranslationResponses.Json(
                new[]
                {
                    new SceneSpec(1, "x", new[] { Act("a1", "y") }, "z",
                        Palette: new EvidenceSpec("v", "descrizione"),
                        Lighting: new EvidenceSpec("w", "descrizione"),
                        Avoid: new[] { new AvoidSpec("u", "descrizione") })
                },
                new SubjectSpec("a1", "Aaa", "k", "d1")),
            "descrizione");

        // Solo parole fornite dalla traduzione e dal profilo: nessuna parola aggiunta dal builder.
        Assert.Equal("z, k, d1, y, x, v, w, clean illustration, flat shading", prompts[0].Positive);
        Assert.Equal("blurry, u", prompts[0].Negative);
    }
}
