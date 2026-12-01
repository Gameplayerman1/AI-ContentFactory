using ContentFactory.Core.Channels;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Channels;

public class ChannelEditorialContextTests
{
    private readonly FakeChannelStore _store = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ChannelService _service;
    private readonly Channel _channel;

    public ChannelEditorialContextTests()
    {
        _service = new ChannelService(_store, new FakeGenerationFormatStore(), _time);
        _channel = _store.AddChannel("Canale");
    }

    // ---- Impostazione e aggiornamento ----

    [Fact]
    public async Task NewChannel_HasEmptyEditorialContextAndNoFormat()
    {
        Assert.Equal(string.Empty, _channel.Audience);
        Assert.Equal(string.Empty, _channel.Guidelines);
        Assert.Equal(string.Empty, _channel.AvoidTopics);
        Assert.Null(_channel.DefaultFormatId);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Set_StoresTrimmedValuesFormatAndUpdatesDate()
    {
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetEditorialContextAsync(
            _channel.Id, "  adulti  ", " tono pratico ", "  politica ", 3);

        Assert.Equal("adulti", result.Audience);
        Assert.Equal("tono pratico", result.Guidelines);
        Assert.Equal("politica", result.AvoidTopics);
        Assert.Equal(3, result.DefaultFormatId);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
    }

    [Fact]
    public async Task Set_CalledAgain_ReplacesPreviousValues()
    {
        await _service.SetEditorialContextAsync(_channel.Id, "a", "g", "t", 1);

        var result = await _service.SetEditorialContextAsync(_channel.Id, "b", "h", "u", 2);

        Assert.Equal(("b", "h", "u", 2), (result.Audience, result.Guidelines, result.AvoidTopics, result.DefaultFormatId));
    }

    [Fact]
    public async Task Set_DoesNotChangeExistingFields()
    {
        var name = _channel.Name;
        var niche = _channel.Niche;
        var tone = _channel.Tone;
        var language = _channel.Language;
        var platform = _channel.Platform;

        await _service.SetEditorialContextAsync(_channel.Id, "a", "g", "t", 1);

        Assert.Equal((name, niche, tone, language, platform),
            (_channel.Name, _channel.Niche, _channel.Tone, _channel.Language, _channel.Platform));
    }

    [Fact]
    public async Task Set_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.SetEditorialContextAsync(999, "a", "g", "t", null));
    }

    // ---- Null e vuoti ----

    [Fact]
    public async Task Set_NullValues_BecomeEmptyStringsAndNullFormat()
    {
        await _service.SetEditorialContextAsync(_channel.Id, "a", "g", "t", 1);

        var result = await _service.SetEditorialContextAsync(_channel.Id, null, null, null, null);

        Assert.Equal(string.Empty, result.Audience);
        Assert.Equal(string.Empty, result.Guidelines);
        Assert.Equal(string.Empty, result.AvoidTopics);
        Assert.Null(result.DefaultFormatId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Set_BlankStrings_BecomeEmpty(string blank)
    {
        var result = await _service.SetEditorialContextAsync(_channel.Id, blank, blank, blank, null);

        Assert.Equal(string.Empty, result.Audience);
        Assert.Equal(string.Empty, result.Guidelines);
        Assert.Equal(string.Empty, result.AvoidTopics);
    }

    // ---- Limiti ----

    [Fact]
    public async Task Set_AtMaxLengths_Succeeds()
    {
        var result = await _service.SetEditorialContextAsync(
            _channel.Id,
            new string('a', Channel.AudienceMaxLength),
            new string('g', Channel.GuidelinesMaxLength),
            new string('t', Channel.AvoidTopicsMaxLength),
            null);

        Assert.Equal(Channel.AudienceMaxLength, result.Audience.Length);
        Assert.Equal(Channel.GuidelinesMaxLength, result.Guidelines.Length);
        Assert.Equal(Channel.AvoidTopicsMaxLength, result.AvoidTopics.Length);
    }

    [Theory]
    [InlineData(nameof(Channel.Audience))]
    [InlineData(nameof(Channel.Guidelines))]
    [InlineData(nameof(Channel.AvoidTopics))]
    public async Task Set_OverMaxLength_ThrowsWithFieldAndKeepsValues(string field)
    {
        await _service.SetEditorialContextAsync(_channel.Id, "a", "g", "t", 1);

        var audience = field == nameof(Channel.Audience) ? new string('x', Channel.AudienceMaxLength + 1) : "a";
        var guidelines = field == nameof(Channel.Guidelines) ? new string('x', Channel.GuidelinesMaxLength + 1) : "g";
        var avoid = field == nameof(Channel.AvoidTopics) ? new string('x', Channel.AvoidTopicsMaxLength + 1) : "t";

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.SetEditorialContextAsync(_channel.Id, audience, guidelines, avoid, 2));

        Assert.Equal(field, ex.Field);
        Assert.Equal(("a", "g", "t", (int?)1), (_channel.Audience, _channel.Guidelines, _channel.AvoidTopics, _channel.DefaultFormatId));
    }

    // ---- DefaultFormatId ----

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(42)]
    public async Task Set_NullOrPositiveFormatId_IsAccepted(int? formatId)
    {
        var result = await _service.SetEditorialContextAsync(_channel.Id, null, null, null, formatId);

        Assert.Equal(formatId, result.DefaultFormatId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Set_ZeroOrNegativeFormatId_ThrowsAndKeepsPreviousValue(int formatId)
    {
        await _service.SetEditorialContextAsync(_channel.Id, "a", null, null, 5);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.SetEditorialContextAsync(_channel.Id, "b", null, null, formatId));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(5, _channel.DefaultFormatId);
        Assert.Equal("a", _channel.Audience);
    }

    // ---- Compatibilità con i metodi esistenti ----

    [Fact]
    public async Task Create_WithoutNewParameters_StillWorksWithDefaultEditorialContext()
    {
        var created = await _service.CreateAsync("Nuovo", ChannelPlatform.TikTok, "Tech", null, "it");

        Assert.Equal(string.Empty, created.Audience);
        Assert.Equal(string.Empty, created.Guidelines);
        Assert.Equal(string.Empty, created.AvoidTopics);
        Assert.Null(created.DefaultFormatId);
    }

    [Fact]
    public async Task Update_KeepsEditorialContextUntouched()
    {
        await _service.SetEditorialContextAsync(_channel.Id, "adulti", "linee", "temi", 7);

        var updated = await _service.UpdateAsync(_channel.Id, "Rinominato", "Altra nicchia", "tono", "en");

        Assert.Equal("Rinominato", updated.Name);
        Assert.Equal("adulti", updated.Audience);
        Assert.Equal("linee", updated.Guidelines);
        Assert.Equal("temi", updated.AvoidTopics);
        Assert.Equal(7, updated.DefaultFormatId);
    }

    [Fact]
    public async Task SetActive_KeepsEditorialContextUntouched()
    {
        await _service.SetEditorialContextAsync(_channel.Id, "adulti", null, null, 7);

        var result = await _service.SetActiveAsync(_channel.Id, false);

        Assert.Equal("adulti", result.Audience);
        Assert.Equal(7, result.DefaultFormatId);
    }
}