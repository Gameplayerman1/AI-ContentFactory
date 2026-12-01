using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Tests.Ideas;

public class IdeaPromptBuilderTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly IReadOnlyList<string> NoTitles = Array.Empty<string>();

    private static Channel NewChannel(
        string name = "NomeCanale", string niche = "NicchiaX", string tone = "TonoX", string language = "it",
        string audience = "PubblicoX", string guidelines = "LineeX", string avoid = "EvitareX",
        ChannelPlatform platform = ChannelPlatform.TikTok)
    {
        var channel = new Channel(name, platform, niche, tone, language, Now);
        channel.SetEditorialContext(audience, guidelines, avoid, null, Now);
        return channel;
    }

    private static string User(Channel channel, int count = 5, string? hint = null, IReadOnlyList<string>? titles = null)
        => IdeaPromptBuilder.Build(channel, count, hint, titles ?? NoTitles).User;

    [Fact]
    public void Build_IncludesAllChannelContext()
    {
        var prompt = User(NewChannel());

        Assert.Contains("Canale: NomeCanale", prompt);
        Assert.Contains("Piattaforma di destinazione: TikTok", prompt);
        Assert.Contains("Nicchia: NicchiaX", prompt);
        Assert.Contains("Pubblico: PubblicoX", prompt);
        Assert.Contains("Tono: TonoX", prompt);
        Assert.Contains("Linee guida: LineeX", prompt);
        Assert.Contains("Argomenti da evitare: EvitareX", prompt);
        Assert.Contains("Lingua dei testi (codice): it", prompt);
    }

    [Fact]
    public void Build_OmitsEmptyOptionalFields()
    {
        var prompt = User(NewChannel(tone: "", audience: "", guidelines: "   ", avoid: ""));

        Assert.DoesNotContain("Tono:", prompt);
        Assert.DoesNotContain("Pubblico:", prompt);
        Assert.DoesNotContain("Linee guida:", prompt);
        Assert.DoesNotContain("Argomenti da evitare:", prompt);
        Assert.Contains("Nicchia: NicchiaX", prompt);
    }

    [Fact]
    public void Build_StatesRequestedCountAndLimits()
    {
        var prompt = User(NewChannel(), count: 7);

        Assert.Contains("esattamente 7", prompt);
        Assert.Contains($"massimo {Idea.TitleMaxLength} caratteri", prompt);
    }

    [Fact]
    public void Build_IncludesTrimmedHintOnlyWhenPresent()
    {
        Assert.Contains("INDICAZIONI AGGIUNTIVE", User(NewChannel(), hint: "  un tema  "));
        Assert.Contains("un tema", User(NewChannel(), hint: "  un tema  "));
        Assert.DoesNotContain("INDICAZIONI AGGIUNTIVE", User(NewChannel(), hint: null));
        Assert.DoesNotContain("INDICAZIONI AGGIUNTIVE", User(NewChannel(), hint: "   "));
    }

    [Fact]
    public void Build_ListsExistingTitlesAsSingleLines()
    {
        var prompt = User(NewChannel(), titles: new[] { "Primo", "Secondo\r\ncon a capo", "  ", "Terzo" });

        Assert.Contains("IDEE GIÀ ESISTENTI", prompt);
        Assert.Contains("- Primo", prompt);
        Assert.Contains("- Secondo con a capo", prompt);
        Assert.Contains("- Terzo", prompt);
        Assert.DoesNotContain("- \r", prompt);
    }

    [Fact]
    public void Build_WithoutExistingTitles_HasNoExistingIdeasSection()
    {
        Assert.DoesNotContain("IDEE GIÀ ESISTENTI", User(NewChannel()));
    }

    [Fact]
    public void Build_IsGenericAndTakesContextOnlyFromTheChannel()
    {
        var neutral = IdeaPromptBuilder.Build(
            NewChannel(niche: "n", tone: "t", audience: "a", guidelines: "g", avoid: "e"), 5, null, NoTitles);

        var text = neutral.System + neutral.User;

        // Nessun riferimento hardcoded a nicchie, pubblici o piattaforme specifiche.
        // (Il canale di prova è su TikTok: l'unica piattaforma citata può essere la sua.)
        foreach (var word in new[] { "bambini", "scienza", "tecnologia", "YouTube", "Shorts" })
        {
            Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("JSON", neutral.System);
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var channel = NewChannel();

        Assert.Equal(
            IdeaPromptBuilder.Build(channel, 5, "tema", new[] { "A" }),
            IdeaPromptBuilder.Build(channel, 5, "tema", new[] { "A" }));
    }

    [Fact]
    public void Build_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => IdeaPromptBuilder.Build(null!, 5, null, NoTitles));
        Assert.Throws<ArgumentNullException>(() => IdeaPromptBuilder.Build(NewChannel(), 5, null, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => IdeaPromptBuilder.Build(NewChannel(), 0, null, NoTitles));
    }
}
