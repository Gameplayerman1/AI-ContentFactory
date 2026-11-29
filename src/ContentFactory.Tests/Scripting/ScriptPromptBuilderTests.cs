using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

public class ScriptPromptBuilderTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Channel NewChannel(
        string tone = "ironico", string audience = "", string guidelines = "", string avoid = "")
    {
        var channel = new Channel("TechDaily", ChannelPlatform.TikTok, "Tecnologia", tone, "it", Now);
        channel.SetEditorialContext(audience, guidelines, avoid, null, Now);
        return channel;
    }

    private static Idea NewIdea(string description = "Una descrizione")
        => new(1, "Titolo idea", description, Now);

    private static GenerationFormat NewFormat(
        int minScenes = 5, int maxScenes = 8, int minSec = 3, int maxSec = 10, int total = 60,
        int hook = 3, string instructions = "")
        => new("F", minScenes, maxScenes, minSec, maxSec, total, hook, instructions, Now);

    private static string User(Channel c, Idea i, GenerationFormat f) => ScriptPromptBuilder.Build(c, i, f).User;

    // ---- Contesto editoriale ----

    [Fact]
    public void Build_IncludesAllEditorialFieldsAndIdea()
    {
        var channel = NewChannel("ironico", "adulti curiosi", "frasi brevi", "politica");

        var user = User(channel, NewIdea(), NewFormat());

        Assert.Contains("Canale: TechDaily", user);
        Assert.Contains("Piattaforma di destinazione: TikTok", user);
        Assert.Contains("Nicchia: Tecnologia", user);
        Assert.Contains("Pubblico: adulti curiosi", user);
        Assert.Contains("Tono: ironico", user);
        Assert.Contains("Linee guida: frasi brevi", user);
        Assert.Contains("Argomenti da evitare: politica", user);
        Assert.Contains("Lingua dei testi (codice): it", user);
        Assert.Contains("Titolo: Titolo idea", user);
        Assert.Contains("Descrizione: Una descrizione", user);
    }

    [Fact]
    public void Build_OmitsEmptyOptionalFields()
    {
        var channel = NewChannel(tone: "", audience: "", guidelines: "   ", avoid: "");

        var user = User(channel, NewIdea(description: ""), NewFormat());

        Assert.DoesNotContain("Pubblico:", user);
        Assert.DoesNotContain("Tono:", user);
        Assert.DoesNotContain("Linee guida:", user);
        Assert.DoesNotContain("Argomenti da evitare:", user);
        Assert.DoesNotContain("Descrizione:", user);
        Assert.Contains("Nicchia: Tecnologia", user);
        Assert.DoesNotContain("Istruzioni aggiuntive", user);
    }

    [Fact]
    public void Build_TrimsFieldValues()
    {
        var channel = NewChannel(audience: "   adulti   ");

        Assert.Contains("Pubblico: adulti" + Environment.NewLine, User(channel, NewIdea(), NewFormat()));
    }

    // ---- Formato ----

    [Fact]
    public void Build_ReportsFormatConstraints()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat(4, 6, 2, 9, 45));

        Assert.Contains("da 4 a 6, in ordine cronologico", user);
        Assert.Contains("da 2 a 9 secondi", user);
        Assert.Contains("non superiore a 45 secondi", user);
    }

    [Fact]
    public void Build_FixedValues_UseExactWording()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat(3, 3, 6, 6, 30));

        Assert.Contains("esattamente 3", user);
        Assert.Contains("Durata di ogni scena: 6 secondi", user);
    }

    [Fact]
    public void Build_UsesAbsoluteLengthConstantsFromScript()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat());

        Assert.Contains($"Titolo: massimo {Script.TitleMaxLength} caratteri", user);
        Assert.Contains($"Hook: massimo {Script.HookMaxLength} caratteri", user);
    }

    [Fact]
    public void Build_FormatInstructions_AreIncludedWhenPresent()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat(instructions: "  chiusura con invito  "));

        Assert.Contains("Istruzioni aggiuntive di formato: chiusura con invito", user);
    }

    // ---- Hook ----

    [Fact]
    public void Build_HookTarget_IsIndicativeAndConvertedToWords()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat(hook: 4));

        Assert.Contains("circa 4 secondi", user);
        Assert.Contains("indicativamente 10 parole", user);
        Assert.Contains("indicativo, non un vincolo rigido", user);
    }

    [Fact]
    public void Build_HookTargetZero_OmitsTimingHint()
    {
        var user = User(NewChannel(), NewIdea(), NewFormat(hook: 0));

        Assert.DoesNotContain("indicativo, non un vincolo rigido", user);
        Assert.DoesNotContain("poter essere letto", user);
        Assert.Contains("Hook: massimo", user);
    }

    // ---- Genericità e struttura ----

    [Fact]
    public void Build_Output_HasNoPlatformOrNicheSpecificRules()
    {
        var prompt = ScriptPromptBuilder.Build(
            new Channel("Canale", ChannelPlatform.Instagram, "Cucina", "", "it", Now),
            NewIdea(), NewFormat());
        var all = prompt.System + prompt.User;

        Assert.DoesNotContain("YouTube", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shorts", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bambini", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fiab", all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Piattaforma di destinazione: Instagram", all);
    }

    [Fact]
    public void Build_SeparatesSystemFromUserAndOrdersSections()
    {
        var prompt = ScriptPromptBuilder.Build(NewChannel(), NewIdea(), NewFormat());

        Assert.Contains("JSON", prompt.System);
        Assert.DoesNotContain("CONTESTO EDITORIALE", prompt.System);

        var context = prompt.User.IndexOf("CONTESTO EDITORIALE", StringComparison.Ordinal);
        var idea = prompt.User.IndexOf("IDEA", StringComparison.Ordinal);
        var format = prompt.User.IndexOf("VINCOLI DI FORMATO", StringComparison.Ordinal);

        Assert.True(context >= 0 && context < idea && idea < format);
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var a = ScriptPromptBuilder.Build(NewChannel(audience: "x"), NewIdea(), NewFormat());
        var b = ScriptPromptBuilder.Build(NewChannel(audience: "x"), NewIdea(), NewFormat());

        Assert.Equal(a, b);
    }

    [Fact]
    public void Build_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ScriptPromptBuilder.Build(null!, NewIdea(), NewFormat()));
        Assert.Throws<ArgumentNullException>(() => ScriptPromptBuilder.Build(NewChannel(), null!, NewFormat()));
        Assert.Throws<ArgumentNullException>(() => ScriptPromptBuilder.Build(NewChannel(), NewIdea(), null!));
    }
}