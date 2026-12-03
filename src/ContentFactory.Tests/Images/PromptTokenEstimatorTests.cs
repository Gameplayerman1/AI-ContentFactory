using ContentFactory.Core.Images;

namespace ContentFactory.Tests.Images;

public class PromptTokenEstimatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Estimate_EmptyText_IsZero(string? text)
    {
        Assert.Equal(0, PromptTokenEstimator.Estimate(text));
    }

    [Fact]
    public void Estimate_ShortWordsCostOneTokenAndPunctuationOneEach()
    {
        Assert.Equal(1, PromptTokenEstimator.Estimate("cat"));
        Assert.Equal(4, PromptTokenEstimator.Estimate("red cat, big")); // red, cat, ",", big
    }

    [Fact]
    public void Estimate_LongWordsCostMoreTokens()
    {
        Assert.Equal(1, PromptTokenEstimator.Estimate("abcdef"));   // 6 caratteri
        Assert.Equal(2, PromptTokenEstimator.Estimate("abcdefg"));  // 7 caratteri
        Assert.Equal(3, PromptTokenEstimator.Estimate("abcdefghijklm")); // 13 caratteri
    }

    [Fact]
    public void Estimate_IsMonotonicWhenTextIsAppended()
    {
        var a = PromptTokenEstimator.Estimate("pigeon, grey feathers");
        var b = PromptTokenEstimator.Estimate("pigeon, grey feathers, peach beak");

        Assert.True(b > a);
    }

    // La stima è approssimata (non è il tokenizer CLIP): un blocco di ~17 parole vale circa 25 token.
    [Fact]
    public void Estimate_OfATypicalSubjectBlock_IsInTheExpectedRange()
    {
        const string text = "small anthropomorphic pigeon, pearl-grey feathers, lilac chest, amber eyes, peach beak and a blue scarf";

        Assert.InRange(PromptTokenEstimator.Estimate(text), 20, 32);
    }
}
