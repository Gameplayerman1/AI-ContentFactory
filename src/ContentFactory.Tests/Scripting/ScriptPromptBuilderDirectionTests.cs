using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

/// <summary>Istruzioni di regia visiva nel prompt di generazione dello script: poche, decisive e generiche.</summary>
public class ScriptPromptBuilderDirectionTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static ScriptPrompt Build(string niche = "Tecnologia", string tone = "ironico", string ideaTitle = "Titolo idea")
    {
        var channel = new Channel("Canale", ChannelPlatform.TikTok, niche, tone, "it", Now);
        channel.SetEditorialContext("adulti", "frasi brevi", "politica", null, Now);
        return ScriptPromptBuilder.Build(
            channel, new Idea(1, ideaTitle, "Descrizione", Now),
            new GenerationFormat("F", 5, 8, 3, 10, 60, 3, "", Now));
    }

    private static string DirectionSection(string user)
        => user[user.IndexOf("REGIA VISIVA", StringComparison.Ordinal)..];

    [Fact]
    public void Build_SystemPrompt_AsksForScreenwriterAndVisualDirector()
    {
        var system = Build().System;

        Assert.Contains("sceneggiatore", system);
        Assert.Contains("regista visivo", system);
        Assert.Contains("JSON", system);
    }

    [Fact]
    public void Build_UserPrompt_DescribesTheCastAndTheFourSceneFields()
    {
        var user = Build().User;

        Assert.Contains("REGIA VISIVA", user);
        foreach (var field in new[]
                 {
                     "\"cast\"", "\"name\"", "\"identifyingTraits\"", "\"event\"", "\"shot\"", "\"composition\"", "\"setting\""
                 })
        {
            Assert.Contains(field, user);
        }
    }

    [Fact]
    public void Build_UserPrompt_NoLongerMentionsTheRemovedFields()
    {
        var user = Build().User;

        foreach (var removed in new[] { "\"appearance\"", "\"staging\"", "\"placement\"", "\"pose\"", "\"action\"", "\"interactions\"", "\"details\"" })
        {
            Assert.DoesNotContain(removed, user);
        }
    }

    [Fact]
    public void Build_UserPrompt_AsksForTwoToFourStableVisualTraitsPerSubject()
    {
        var user = Build().User;

        Assert.Contains("da 2 a 4", user);
        Assert.Contains("Il primo dice che cosa è il soggetto", user);
        Assert.Contains("valgono per tutte le scene e non cambiano", user);
        Assert.Contains("plausibili per quel tipo di soggetto", user);
    }

    [Fact]
    public void Build_UserPrompt_CoversTheEssentialDirectionRules()
    {
        var section = DirectionSection(Build().User);

        Assert.Contains("evento concreto", section);                       // ogni scena è un evento
        Assert.Contains("inquadratura e angolazione scelte per far capire", section);
        Assert.Contains("descrizione naturale e completa", section);       // composizione unitaria
        Assert.Contains("Chiama i soggetti con il loro nome del cast", section);
        Assert.Contains("Azioni e interazioni devono potersi vedere", section);
        Assert.Contains("Pose e azioni sono coerenti", section);
        Assert.Contains("un solo posto", section);
        Assert.Contains("evento diverso che fa avanzare la storia", section); // progressione
        Assert.Contains("Non ripetere inquadratura, ambiente o composizione", section);
        Assert.Contains("non lasciarli solo nella narrazione", section);
        Assert.Contains("Ogni scena si capisce da sola", section);
        Assert.Contains("Non inventare elementi", section);
    }

    [Fact]
    public void Build_UserPrompt_IsMuchSmallerThanBefore()
    {
        var user = Build().User;
        var section = DirectionSection(user);

        // Obiettivo: poche istruzioni decisive (circa 500 token per la regia, contro i circa 2.500 di prima).
        Assert.InRange(section.Length, 800, 2000);
        // Prompt completo (contesto, vincoli e regia) ampiamente sotto i 3.058 token del peggiore caso reale.
        Assert.True(user.Length < 3600, $"prompt utente di {user.Length} caratteri");
    }

    [Fact]
    public void Build_UserPrompt_KeepsSectionOrderAndEditorialContext()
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

    // ---- Genericità ----

    [Fact]
    public void Build_DirectionSection_HasNoContentTypeSpecificRules()
    {
        var section = DirectionSection(Build().User).ToLowerInvariant();

        foreach (var word in new[]
                 {
                     "fiab", "bambin", "animal", "antropomorf", "youtube", "tiktok", "shorts", "volpe", "fiume",
                     " mare ", "foce", "favola", "tartaruga", "uccell", "personaggi"
                 })
        {
            Assert.DoesNotContain(word, section);
        }
    }

    [Theory]
    [InlineData("Tecnologia", "ironico")]
    [InlineData("Fiabe per bambini", "dolce")]
    [InlineData("Prodotti industriali", "tecnico")]
    [InlineData("Paesaggi e viaggi", "poetico")]
    public void Build_DirectionSection_IsIdenticalForAnyChannelAndIdea(string niche, string tone)
    {
        var reference = DirectionSection(Build("Tecnologia", "ironico", "Una idea").User);

        Assert.Equal(reference, DirectionSection(Build(niche, tone, "Un'altra idea completamente diversa").User));
    }
}
