using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

public class SceneDirectionComposerTests
{
    private static CastMember Member(string name, params string[] traits) => new(name, traits);

    private static DirectedScene Direction(
        string ev = "", string shot = "", string composition = "", string setting = "")
        => new(ev, shot, composition, setting);

    private static readonly CastMember[] Cast =
    {
        Member("Lilli", "piccolo piccione", "piume grigio-perla", "petto lilla"),
        Member("Pippo", "coniglietto", "pelo color crema", "fiocco azzurro sulla testa")
    };

    // ---- Composizione ----

    [Fact]
    public void Compose_UsesShotEventCompositionAndSettingInThatOrder()
    {
        var text = SceneDirectionComposer.Compose(null, Direction(
            ev: "Il portatore consegna il pacco", shot: "Campo medio laterale",
            composition: "Il portatore a sinistra tende il pacco verso la porta a destra",
            setting: "Un corridoio stretto con la porta in fondo"));

        Assert.Equal(
            "Campo medio laterale. Il portatore consegna il pacco. " +
            "Il portatore a sinistra tende il pacco verso la porta a destra. Un corridoio stretto con la porta in fondo.",
            text);
    }

    [Fact]
    public void Compose_AddsOnlyPunctuation_EveryWordComesFromTheModel()
    {
        var text = SceneDirectionComposer.Compose(null, Direction("evento uno", "campo due", "composizione tre", "ambiente quattro"));

        Assert.Equal("Campo due. Evento uno. Composizione tre. Ambiente quattro.", text);
    }

    [Fact]
    public void Compose_NormalizesSpacesAndKeepsExistingPunctuation()
    {
        var text = SceneDirectionComposer.Compose(null, Direction(
            ev: "  evento   con   spazi  ", shot: "Campo largo!", composition: "Frase uno. Frase due.", setting: "luogo…"));

        Assert.Equal("Campo largo! Evento con spazi. Frase uno. Frase due. Luogo…", text);
    }

    [Fact]
    public void Compose_IdenticalSentencesAreWrittenOnce()
    {
        var text = SceneDirectionComposer.Compose(null, Direction(ev: "La volpe corre.", composition: "la volpe corre"));

        Assert.Equal("La volpe corre.", text);
    }

    [Fact]
    public void Compose_IsDeterministic()
    {
        var scene = Direction("Lilli porge un fiore a Pippo", "Primo piano", "Lilli a sinistra, Pippo a destra", "Giardino");

        Assert.Equal(SceneDirectionComposer.Compose(Cast, scene), SceneDirectionComposer.Compose(Cast, scene));
    }

    // ---- Identità del cast ----

    [Fact]
    public void Compose_AttachesTheCastTraitsAfterTheFirstMentionOfEachSubject()
    {
        var text = SceneDirectionComposer.Compose(Cast, Direction(
            ev: "Lilli porge un fiore a Pippo",
            shot: "Campo medio frontale",
            composition: "Lilli è al centro con un'ala protesa, Pippo è a destra e guarda Lilli",
            setting: "Giardino con un vialetto"));

        Assert.Equal(
            "Campo medio frontale. " +
            "Lilli (piccolo piccione, piume grigio-perla, petto lilla) porge un fiore a Pippo " +
            "(coniglietto, pelo color crema, fiocco azzurro sulla testa). " +
            "Lilli è al centro con un'ala protesa, Pippo è a destra e guarda Lilli. Giardino con un vialetto.",
            text);
    }

    [Fact]
    public void Compose_TheSameTraitsAppearInEverySceneWhereTheSubjectAppears()
    {
        var scenes = new[]
        {
            Direction("Lilli vola sopra il giardino", composition: "Lilli in alto a sinistra"),
            Direction("Pippo saluta", composition: "Pippo in primo piano"),
            Direction("Lilli atterra accanto a Pippo", composition: "Lilli a destra")
        };

        var texts = SceneDirectionComposer.ComposeAll(Cast, scenes);

        Assert.Contains("Lilli (piccolo piccione, piume grigio-perla, petto lilla)", texts[0]);
        Assert.DoesNotContain("Lilli (", texts[1]);
        Assert.Contains("Pippo (coniglietto, pelo color crema, fiocco azzurro sulla testa)", texts[1]);
        Assert.Contains("Lilli (piccolo piccione, piume grigio-perla, petto lilla)", texts[2]);
        Assert.Contains("Pippo (coniglietto, pelo color crema, fiocco azzurro sulla testa)", texts[2]);
    }

    [Fact]
    public void Compose_TraitsAreAttachedOnlyOncePerScene()
    {
        var text = SceneDirectionComposer.Compose(Cast, Direction(
            ev: "Lilli guarda Lilli nello specchio", composition: "Lilli è al centro"));

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"\(piccolo piccione"));
    }

    [Fact]
    public void Compose_NameMatchingIgnoresCaseAndRespectsWordBoundaries()
    {
        var cast = new[] { Member("Sole", "disco giallo") };

        var text = SceneDirectionComposer.Compose(cast, Direction(
            ev: "il solenne corteo passa", composition: "il sole tramonta dietro la collina"));

        Assert.Contains("il solenne corteo", text, StringComparison.OrdinalIgnoreCase); // "Sole" non è dentro "solenne"
        Assert.Contains("sole (disco giallo) tramonta", text);
    }

    [Fact]
    public void Compose_LongerNamePrevailsOverAnOverlappingShorterOne()
    {
        var cast = new[] { Member("Luna", "sfera bianca"), Member("Luna Rossa", "barca a vela rossa") };

        var text = SceneDirectionComposer.Compose(cast, Direction(composition: "Luna Rossa naviga e Luna sorge"));

        Assert.Equal("Luna Rossa (barca a vela rossa) naviga e Luna (sfera bianca) sorge.", text);
    }

    [Fact]
    public void Compose_NamesWithRegexCharactersAreHandledLiterally()
    {
        var cast = new[] { Member("R2.D2 (v1)", "cilindro blu e bianco") };

        var text = SceneDirectionComposer.Compose(cast, Direction(composition: "R2.D2 (v1) avanza, R2xD2 no"));

        Assert.Equal("R2.D2 (v1) (cilindro blu e bianco) avanza, R2xD2 no.", text);
    }

    [Fact]
    public void Compose_TraitsAreCleanedAndDeduplicatedButNeverTruncatedOrInvented()
    {
        var cast = new[] { Member("Atlas", " scocca bianca. ", "scocca bianca", "", "  antenna   corta ") };

        var text = SceneDirectionComposer.Compose(cast, Direction(composition: "Atlas guarda a sinistra"));

        Assert.Equal("Atlas (scocca bianca, antenna corta) guarda a sinistra.", text);
    }

    // ---- Robustezza ----

    [Fact]
    public void Compose_NameNotInTheText_AddsNothing()
    {
        var text = SceneDirectionComposer.Compose(Cast, Direction(ev: "Un cancello si apre", composition: "Il cancello è al centro"));

        Assert.Equal("Un cancello si apre. Il cancello è al centro.", text);
    }

    [Fact]
    public void Compose_UnknownSubjectsStayAsWrittenWithoutLabelsOrInventedFeatures()
    {
        var text = SceneDirectionComposer.Compose(Cast, Direction(composition: "Una lanterna oscilla sopra Lilli"));

        Assert.Equal("Una lanterna oscilla sopra Lilli (piccolo piccione, piume grigio-perla, petto lilla).", text);
    }

    [Fact]
    public void Compose_NullOrEmptyCast_ReturnsTheTextAsWritten()
    {
        var scene = Direction(composition: "Lilli saluta");

        Assert.Equal("Lilli saluta.", SceneDirectionComposer.Compose(null, scene));
        Assert.Equal("Lilli saluta.", SceneDirectionComposer.Compose(Array.Empty<CastMember>(), scene));
    }

    [Fact]
    public void Compose_CastMembersWithoutNameOrTraits_AreIgnored()
    {
        var cast = new CastMember?[]
        {
            Member(""), Member("   ", "tratto"), Member("Vuoto"), new("Nullo", null!), null, Member("Lilli", "piccione")
        };

        var text = SceneDirectionComposer.Compose(cast!, Direction(composition: "Vuoto e Nullo e Lilli"));

        Assert.Equal("Vuoto e Nullo e Lilli (piccione).", text);
    }

    [Fact]
    public void Compose_DuplicateCastNames_FirstWins()
    {
        var cast = new[] { Member("Lilli", "primo"), Member("lilli", "secondo") };

        Assert.Equal("Lilli (primo) saluta.", SceneDirectionComposer.Compose(cast, Direction(composition: "Lilli saluta")));
    }

    [Fact]
    public void Compose_MissingFields_ComposesWhatIsThereWithoutEmptyLabels()
    {
        Assert.Equal("Solo evento.", SceneDirectionComposer.Compose(Cast, Direction(ev: "solo evento")));
        Assert.Equal("Campo largo. Prato.", SceneDirectionComposer.Compose(Cast, Direction(shot: "campo largo", setting: "prato")));
        Assert.Equal(string.Empty, SceneDirectionComposer.Compose(Cast, Direction()));
        Assert.Equal(string.Empty, SceneDirectionComposer.Compose(Cast, Direction("  ", " ", "\t", "\n")));
    }

    [Fact]
    public void Compose_NullFieldsInTheRecord_AreTreatedAsMissing()
    {
        var text = SceneDirectionComposer.Compose(Cast, new DirectedScene(null!, null!, "Lilli saluta", null!));

        Assert.StartsWith("Lilli (", text);
    }

    [Fact]
    public void DirectedScene_IsEmpty_OnlyWhenEveryFieldIsBlank()
    {
        Assert.True(Direction().IsEmpty);
        Assert.True(Direction(" ", "\t", "", " ").IsEmpty);
        Assert.False(Direction(setting: "x").IsEmpty);
        Assert.False(Direction(ev: "x").IsEmpty);
    }

    [Fact]
    public void Compose_NeverTruncates_EvenWhenVeryLong()
    {
        var words = string.Join(" ", Enumerable.Range(1, 600).Select(i => $"parola{i}"));

        var text = SceneDirectionComposer.Compose(Cast, Direction(composition: words));

        Assert.True(text.Length > 2000);
        Assert.Contains("parola600", text);
    }

    [Fact]
    public void ComposeAll_KeepsTheOrderOfTheScenes()
    {
        var texts = SceneDirectionComposer.ComposeAll(null, new[]
        {
            Direction(ev: "uno"), Direction(ev: "due"), Direction(ev: "tre")
        });

        Assert.Equal(new[] { "Uno.", "Due.", "Tre." }, texts.ToArray());
    }

    // ---- Genericità ----

    [Theory]
    [InlineData("Router", "scatola nera rettangolare", "antenne dorate", "Il Router lampeggia sulla scrivania", "Router (scatola nera rettangolare, antenne dorate) lampeggia")]
    [InlineData("Aurora", "donna con cappotto verde", "capelli neri corti", "Aurora apre la porta", "Aurora (donna con cappotto verde, capelli neri corti) apre")]
    [InlineData("Valle", "vallata ampia", "pendii boscosi", "La Valle si vede dall'alto", "Valle (vallata ampia, pendii boscosi) si vede")]
    public void Compose_WorksForAnyKindOfSubject(string name, string t1, string t2, string composition, string expected)
    {
        var text = SceneDirectionComposer.Compose(new[] { Member(name, t1, t2) }, Direction(composition: composition));

        Assert.Contains(expected, text);
    }

    [Fact]
    public void Compose_WorksWithNonLatinScripts()
    {
        var cast = new[] { Member("Лиса", "рыжая лиса", "белый хвост") };

        var text = SceneDirectionComposer.Compose(cast, Direction(composition: "Лиса стоит слева"));

        Assert.Equal("Лиса (рыжая лиса, белый хвост) стоит слева.", text);
    }
}
