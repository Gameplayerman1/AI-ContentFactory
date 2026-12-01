using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Ideas;

public class IdeaServiceCreateManyTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _store = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly IdeaService _service;
    private readonly Channel _channel;

    public IdeaServiceCreateManyTests()
    {
        _service = new IdeaService(_store, _channels, _time);
        _channel = _channels.AddChannel("Canale");
    }

    private static IdeaDraft Draft(string? title, string? description = null) => new(title, description);

    [Fact]
    public async Task CreateMany_ValidDrafts_SavesAllAsNewInASingleOperation()
    {
        var result = await _service.CreateManyAsync(
            _channel.Id, new[] { Draft("  Uno ", " d1 "), Draft("Due", null) });

        Assert.Equal(new[] { "Uno", "Due" }, result.Created.Select(i => i.Title).ToArray());
        Assert.Equal(new[] { "d1", string.Empty }, result.Created.Select(i => i.Description).ToArray());
        Assert.All(result.Created, i =>
        {
            Assert.Equal(IdeaStatus.New, i.Status);
            Assert.Equal(_channel.Id, i.ChannelId);
            Assert.True(i.Id > 0);
        });
        Assert.Equal(0, result.SkippedDuplicates);
        Assert.Equal(1, _store.AddRangeCalls);
        Assert.Equal(0, _store.AddCalls);
        Assert.Equal(2, _store.Count);
    }

    [Fact]
    public async Task CreateMany_InvalidTitle_ThrowsWithRowFieldAndSavesNothing()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(_channel.Id, new[] { Draft("Valida"), Draft("  ") }));

        Assert.Equal("Ideas[1].Title", ex.Field);
        Assert.Equal(0, _store.Count);
        Assert.Equal(0, _store.AddRangeCalls);
    }

    [Fact]
    public async Task CreateMany_DescriptionTooLong_ThrowsWithRowFieldAndSavesNothing()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(
                _channel.Id, new[] { Draft("Uno", new string('d', Idea.DescriptionMaxLength + 1)), Draft("Due") }));

        Assert.Equal("Ideas[0].Description", ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task CreateMany_TitleAtMaxLengthIsAccepted_AboveIsRejected()
    {
        await _service.CreateManyAsync(_channel.Id, new[] { Draft(new string('t', Idea.TitleMaxLength)) });

        await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(_channel.Id, new[] { Draft(new string('u', Idea.TitleMaxLength + 1)) }));

        Assert.Equal(1, _store.Count);
    }

    [Fact]
    public async Task CreateMany_NoDrafts_Throws()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(_channel.Id, Array.Empty<IdeaDraft>()));

        Assert.Equal("Ideas", ex.Field);
        await Assert.ThrowsAsync<IdeaValidationException>(() => _service.CreateManyAsync(_channel.Id, null!));
    }

    [Fact]
    public async Task CreateMany_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.CreateManyAsync(999, new[] { Draft("Uno") }));
    }

    [Fact]
    public async Task CreateMany_InactiveChannel_ThrowsAndSavesNothing()
    {
        var inactive = _channels.AddChannel("Spento", isActive: false);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(inactive.Id, new[] { Draft("Uno") }));

        Assert.Equal(nameof(Idea.ChannelId), ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task CreateMany_SkipsTitlesAlreadyInTheChannelIgnoringCaseAndSpaces()
    {
        await _service.CreateAsync(_channel.Id, "Esistente", null);

        var result = await _service.CreateManyAsync(
            _channel.Id, new[] { Draft(" ESISTENTE "), Draft("Nuova") });

        Assert.Equal(new[] { "Nuova" }, result.Created.Select(i => i.Title).ToArray());
        Assert.Equal(1, result.SkippedDuplicates);
        Assert.Equal(2, _store.Count);
    }

    [Fact]
    public async Task CreateMany_SkipsRepeatedTitlesInTheSameBatch()
    {
        var result = await _service.CreateManyAsync(
            _channel.Id, new[] { Draft("Uguale"), Draft("uguale"), Draft("Altra") });

        Assert.Equal(new[] { "Uguale", "Altra" }, result.Created.Select(i => i.Title).ToArray());
        Assert.Equal(1, result.SkippedDuplicates);
    }

    [Fact]
    public async Task CreateMany_AllDuplicates_CreatesNothingAndDoesNotWrite()
    {
        await _service.CreateAsync(_channel.Id, "Esistente", null);

        var result = await _service.CreateManyAsync(_channel.Id, new[] { Draft("Esistente") });

        Assert.Empty(result.Created);
        Assert.Equal(1, result.SkippedDuplicates);
        Assert.Equal(0, _store.AddRangeCalls);
    }

    [Fact]
    public async Task CreateMany_SubmittedTwice_DoesNotCreateDuplicates()
    {
        var drafts = new[] { Draft("Uno"), Draft("Due") };

        await _service.CreateManyAsync(_channel.Id, drafts);
        var second = await _service.CreateManyAsync(_channel.Id, drafts);

        Assert.Empty(second.Created);
        Assert.Equal(2, second.SkippedDuplicates);
        Assert.Equal(2, _store.Count);
    }

    [Fact]
    public async Task CreateMany_ValidationRunsBeforeDuplicateHandling()
    {
        await _service.CreateAsync(_channel.Id, "Esistente", null);

        await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateManyAsync(_channel.Id, new[] { Draft("Esistente"), Draft(" ") }));

        Assert.Equal(1, _store.Count);
    }
}
