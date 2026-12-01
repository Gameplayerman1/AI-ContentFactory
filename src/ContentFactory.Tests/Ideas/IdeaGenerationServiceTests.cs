using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Ideas;

public class IdeaGenerationServiceTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _ideaStore = new();
    private readonly FakeTextGenerator _generator = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly IdeaService _ideas;
    private readonly IdeaGenerationService _service;
    private readonly Channel _channel;

    public IdeaGenerationServiceTests()
    {
        _ideas = new IdeaService(_ideaStore, _channels, _time);
        _service = new IdeaGenerationService(
            _generator, new ChannelService(_channels, new FakeGenerationFormatStore(), _time), _ideas);
        _channel = _channels.AddChannel("TechDaily");
    }

    private static string Json(params (string? Title, string? Description)[] ideas)
        => JsonSerializer.Serialize(new
        {
            ideas = ideas.Select(i => new { title = i.Title, description = i.Description })
        });

    // ---- Esito positivo ----

    [Fact]
    public async Task Propose_ValidResponse_ReturnsTrimmedProposalsAndSavesNothing()
    {
        _generator.Response = Json((" Primo ", " desc 1 "), ("Secondo", null));

        var result = await _service.ProposeAsync(_channel.Id, 2, null);

        Assert.Equal(new[] { "Primo", "Secondo" }, result.Proposals.Select(p => p.Title).ToArray());
        Assert.Equal(new[] { "desc 1", string.Empty }, result.Proposals.Select(p => p.Description).ToArray());
        Assert.Equal(0, result.DiscardedCount);
        Assert.Equal(1, _generator.Calls);

        // Nessuna scrittura: le proposte non sono idee finché l'utente non le salva.
        Assert.Equal(0, _ideaStore.Count);
        Assert.Equal(0, _ideaStore.AddCalls);
        Assert.Equal(0, _ideaStore.AddRangeCalls);
    }

    [Fact]
    public async Task Propose_PromptContainsChannelContextCountAndHint()
    {
        _generator.Response = Json(("Idea", ""));

        await _service.ProposeAsync(_channel.Id, 4, "  un tema  ");

        var prompt = _generator.LastUserPrompt!;
        Assert.Contains("TechDaily", prompt);
        Assert.Contains("Nicchia: Tech", prompt);
        Assert.Contains("esattamente 4", prompt);
        Assert.Contains("un tema", prompt);
        Assert.Contains("JSON", _generator.LastSystemPrompt);
    }

    [Fact]
    public async Task Propose_KeepsAtMostTheRequestedCount()
    {
        _generator.Response = Json(("A", ""), ("B", ""), ("C", ""), ("D", ""), ("E", ""));

        var result = await _service.ProposeAsync(_channel.Id, 3, null);

        Assert.Equal(new[] { "A", "B", "C" }, result.Proposals.Select(p => p.Title).ToArray());
    }

    // ---- Scarti ----

    [Fact]
    public async Task Propose_DiscardsInvalidProposalsAndCountsThem()
    {
        _generator.Response = Json(
            ("Valida", "ok"),
            ("  ", "titolo vuoto"),
            (null, "titolo nullo"),
            (new string('t', Idea.TitleMaxLength + 1), "titolo lungo"),
            ("Descrizione lunga", new string('d', Idea.DescriptionMaxLength + 1)));

        var result = await _service.ProposeAsync(_channel.Id, 5, null);

        Assert.Equal(new[] { "Valida" }, result.Proposals.Select(p => p.Title).ToArray());
        Assert.Equal(4, result.DiscardedCount);
    }

    [Fact]
    public async Task Propose_AcceptsValuesAtTheLimits()
    {
        _generator.Response = Json(
            (new string('t', Idea.TitleMaxLength), new string('d', Idea.DescriptionMaxLength)));

        var result = await _service.ProposeAsync(_channel.Id, 1, null);

        Assert.Single(result.Proposals);
        Assert.Equal(0, result.DiscardedCount);
    }

    [Fact]
    public async Task Propose_DiscardsDuplicatesWithinTheResponseIgnoringCase()
    {
        _generator.Response = Json(("Idea uno", ""), ("IDEA UNO", "altra"), ("Idea due", ""));

        var result = await _service.ProposeAsync(_channel.Id, 5, null);

        Assert.Equal(new[] { "Idea uno", "Idea due" }, result.Proposals.Select(p => p.Title).ToArray());
        Assert.Equal(1, result.DiscardedCount);
    }

    [Fact]
    public async Task Propose_DiscardsTitlesAlreadyInTheChannelAndListsThemInThePrompt()
    {
        await _ideas.CreateAsync(_channel.Id, "Idea esistente", null);
        _generator.Response = Json(("idea ESISTENTE", ""), ("Nuova", ""));

        var result = await _service.ProposeAsync(_channel.Id, 5, null);

        Assert.Equal(new[] { "Nuova" }, result.Proposals.Select(p => p.Title).ToArray());
        Assert.Equal(1, result.DiscardedCount);
        Assert.Contains("- Idea esistente", _generator.LastUserPrompt);
    }

    [Fact]
    public async Task Propose_PromptListsOnlyTheMostRecentTitlesButDuplicatesAreCheckedAgainstAll()
    {
        var total = IdeaGenerationService.ExistingTitlesInPrompt + 1;
        for (var i = 1; i <= total; i++)
        {
            await _ideas.CreateAsync(_channel.Id, $"Titolo numero {i:000}", null);
        }

        _generator.Response = Json(("Titolo numero 001", ""), ("Un'altra", ""));

        var result = await _service.ProposeAsync(_channel.Id, 5, null);

        // La più vecchia non è nel prompt, ma la proposta uguale viene comunque scartata.
        Assert.DoesNotContain("Titolo numero 001", _generator.LastUserPrompt);
        Assert.Contains($"Titolo numero {total:000}", _generator.LastUserPrompt);
        Assert.Equal(new[] { "Un'altra" }, result.Proposals.Select(p => p.Title).ToArray());
    }

    [Theory]
    [InlineData("""{ "ideas": [] }""")]
    [InlineData("{}")]
    [InlineData("""{ "ideas": [ { "title": "", "description": "x" } ] }""")]
    public async Task Propose_NoValidProposal_ThrowsExplicitErrorWithoutRetry(string json)
    {
        _generator.Response = json;

        var ex = await Assert.ThrowsAsync<TextGenerationException>(
            () => _service.ProposeAsync(_channel.Id, 3, null));

        Assert.Contains("non ha prodotto idee valide", ex.Message);
        Assert.Equal(1, _generator.Calls);
        Assert.Equal(0, _ideaStore.Count);
    }

    // ---- Errori del generatore ----

    [Fact]
    public async Task Propose_MalformedJson_ThrowsTextGenerationExceptionWithoutRetry()
    {
        _generator.Response = "questo non è json";

        await Assert.ThrowsAsync<TextGenerationException>(() => _service.ProposeAsync(_channel.Id, 3, null));

        Assert.Equal(1, _generator.Calls);
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Propose_GeneratorFails_PropagatesWithoutRetry()
    {
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        var ex = await Assert.ThrowsAsync<TextGenerationException>(
            () => _service.ProposeAsync(_channel.Id, 3, null));

        Assert.Equal("Ollama non raggiungibile", ex.Message);
        Assert.Equal(1, _generator.Calls);
    }

    // ---- Validazione dei parametri ----

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(IdeaGenerationService.MaxCount + 1)]
    public async Task Propose_CountOutOfRange_ThrowsWithoutCallingGenerator(int count)
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.ProposeAsync(_channel.Id, count, null));

        Assert.Equal("Count", ex.Field);
        Assert.Equal(0, _generator.Calls);
    }

    [Theory]
    [InlineData(IdeaGenerationService.MinCount)]
    [InlineData(IdeaGenerationService.MaxCount)]
    public async Task Propose_CountAtTheBounds_IsAccepted(int count)
    {
        _generator.Response = Json(("Idea", ""));

        await _service.ProposeAsync(_channel.Id, count, null);

        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Propose_HintOverTheLimit_Throws_AtTheLimitIsAccepted()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.ProposeAsync(_channel.Id, 3, new string('x', IdeaGenerationService.HintMaxLength + 1)));

        Assert.Equal("Hint", ex.Field);
        Assert.Equal(0, _generator.Calls);

        _generator.Response = Json(("Idea", ""));
        await _service.ProposeAsync(_channel.Id, 3, new string('x', IdeaGenerationService.HintMaxLength));
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task Propose_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ProposeAsync(999, 3, null));

        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Propose_InactiveChannel_ThrowsWithoutCallingGenerator()
    {
        var inactive = _channels.AddChannel("Spento", isActive: false);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.ProposeAsync(inactive.Id, 3, null));

        Assert.Equal(nameof(Idea.ChannelId), ex.Field);
        Assert.Equal(0, _generator.Calls);
    }
}
