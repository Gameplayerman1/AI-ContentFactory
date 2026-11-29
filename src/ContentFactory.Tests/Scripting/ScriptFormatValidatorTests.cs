using ContentFactory.Core.Formats;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Tests.Scripting;

public class ScriptFormatValidatorTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static GenerationFormat Format(int hook = 3)
        => new("F", 3, 5, 3, 10, 30, hook, string.Empty, Now);

    private static Script ScriptWith(params SceneInput[] scenes)
    {
        var script = new Script(1, "Titolo", "Hook", Now);
        script.ReplaceScenes(scenes, Now);
        return script;
    }

    private static SceneInput S(int seconds, string n = "N", string v = "V") => new(n, v, seconds);

    private static Script Sec(params int[] seconds) => ScriptWith(seconds.Select(s => S(s)).ToArray());

    [Fact]
    public void Valid_Script_HasNoIssues()
    {
        var result = ScriptFormatValidator.Validate(Sec(5, 5, 5, 5), Format());

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(string.Empty, result.ToText());
    }

    [Fact]
    public void Valid_AtExactBoundaries_IsAccepted()
    {
        // 3 scene da 10 s = 30 s totali: minimo scene, durata massima e totale al limite.
        Assert.True(ScriptFormatValidator.Validate(Sec(10, 10, 10), Format()).IsValid);
        // 5 scene da 3 s: massimo scene, durata minima.
        Assert.True(ScriptFormatValidator.Validate(Sec(3, 3, 3, 3, 3), Format()).IsValid);
    }

    [Fact]
    public void TooFewScenes_IsReported()
    {
        var result = ScriptFormatValidator.Validate(Sec(5, 5), Format());

        var issue = Assert.Single(result.Issues);
        Assert.Equal("Scenes", issue.Field);
        Assert.Contains("da 3 a 5", issue.Message);
    }

    [Fact]
    public void TooManyScenes_IsReported()
    {
        var result = ScriptFormatValidator.Validate(Sec(3, 3, 3, 3, 3, 3), Format());

        Assert.Contains(result.Issues, i => i.Field == "Scenes" && i.Message.Contains("da 3 a 5"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(11)]
    public void SceneDurationOutsideFormat_IsReportedWithIndexedField(int seconds)
    {
        var result = ScriptFormatValidator.Validate(Sec(5, seconds, 5), Format());

        var issue = Assert.Single(result.Issues);
        Assert.Equal("Scenes[1].EstimatedDurationSeconds", issue.Field);
        Assert.Contains("Scena 2", issue.Message);
        Assert.Contains("da 3 a 10", issue.Message);
    }

    [Fact]
    public void TotalDurationAboveLimit_IsReported()
    {
        var result = ScriptFormatValidator.Validate(Sec(10, 10, 10, 3), Format());

        var issue = Assert.Single(result.Issues);
        Assert.Equal("Scenes", issue.Field);
        Assert.Contains("33", issue.Message);
        Assert.Contains("30", issue.Message);
    }

    [Theory]
    [InlineData("", "V", "Narration")]
    [InlineData("   ", "V", "Narration")]
    [InlineData("N", "", "VisualDescription")]
    [InlineData("N", "  ", "VisualDescription")]
    public void MissingSceneContent_IsReported(string narration, string visual, string property)
    {
        var script = ScriptWith(S(5), S(5, narration, visual), S(5));

        var result = ScriptFormatValidator.Validate(script, Format());

        var issue = Assert.Single(result.Issues);
        Assert.Equal($"Scenes[1].{property}", issue.Field);
    }

    [Fact]
    public void MultipleProblems_AreAllReportedDeterministically()
    {
        // 2 scene (poche), la prima senza narrazione e con durata 1 s, totale basso.
        var script = ScriptWith(S(1, n: ""), S(11));

        var first = ScriptFormatValidator.Validate(script, Format());
        var second = ScriptFormatValidator.Validate(script, Format());

        Assert.Equal(
            new[]
            {
                "Scenes",
                "Scenes[0].Narration",
                "Scenes[0].EstimatedDurationSeconds",
                "Scenes[1].EstimatedDurationSeconds"
            },
            first.Issues.Select(i => i.Field).ToArray());
        Assert.Equal(first.Issues, second.Issues);
        Assert.Equal(4, first.ToText().Split('\n').Length);
        Assert.All(first.ToText().Split('\n'), line => Assert.StartsWith("- ", line));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(100)]
    public void HookTargetSeconds_NeverInvalidatesScript(int hookTarget)
    {
        var script = ScriptWith(S(5), S(5), S(5));
        script.Update("Titolo", new string('h', Script.HookMaxLength), Now);

        Assert.True(ScriptFormatValidator.Validate(script, Format(hookTarget)).IsValid);
    }

    [Fact]
    public void SceneBelowAbsoluteMinimum_IsReportedAsAbsoluteLimitOnly()
    {
        // Formato incoerente (minimo 0) che accetterebbe 0 s: il limite assoluto prevale, senza doppia segnalazione.
        var format = new GenerationFormat("X", 1, 3, 0, 10, 100, 0, string.Empty, Now);
        var script = ScriptWith(S(Scene.MinDurationSeconds - 1));

        var result = ScriptFormatValidator.Validate(script, format);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("Scenes[0].EstimatedDurationSeconds", issue.Field);
        Assert.Contains("limite assoluto", issue.Message);
    }

    [Fact]
    public void SceneAboveAbsoluteMaximum_IsReportedAsAbsoluteLimit()
    {
        var format = new GenerationFormat("X", 1, 3, 1, 500, 1000, 0, string.Empty, Now);
        var script = ScriptWith(S(Scene.MaxDurationSeconds + 1));

        var result = ScriptFormatValidator.Validate(script, format);

        Assert.Contains(result.Issues, i => i.Message.Contains("limite assoluto"));
    }

    [Fact]
    public void MoreScenesThanAbsoluteLimit_IsReportedAsAbsoluteLimit()
    {
        var format = new GenerationFormat("X", 1, Script.MaxScenes + 5, 1, 10, 10_000, 0, string.Empty, Now);
        var script = ScriptWith(Enumerable.Range(0, Script.MaxScenes + 1).Select(_ => S(5)).ToArray());

        var result = ScriptFormatValidator.Validate(script, format);

        Assert.Contains(result.Issues, i => i.Field == "Scenes" && i.Message.Contains("limite assoluto"));
    }

    [Fact]
    public void ScriptWithoutScenes_ReportsSceneCount()
    {
        var result = ScriptFormatValidator.Validate(new Script(1, "T", "H", Now), Format());

        Assert.Contains(result.Issues, i => i.Field == "Scenes");
    }

    [Fact]
    public void Validate_DoesNotModifyScript()
    {
        var script = Sec(5, 5);
        var updated = script.UpdatedAtUtc;

        ScriptFormatValidator.Validate(script, Format());

        Assert.Equal(2, script.Scenes.Count);
        Assert.Equal(updated, script.UpdatedAtUtc);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ScriptFormatValidator.Validate(null!, Format()));
        Assert.Throws<ArgumentNullException>(() => ScriptFormatValidator.Validate(Sec(5), null!));
    }
}