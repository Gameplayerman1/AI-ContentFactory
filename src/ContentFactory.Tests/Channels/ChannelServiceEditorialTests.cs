using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Channels;

public class ChannelServiceEditorialTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeGenerationFormatStore _formats = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ChannelService _service;

    public ChannelServiceEditorialTests()
    {
        _service = new ChannelService(_channels, _formats, _time);
    }

    private static ChannelEditorialSettings Settings(
        string? audience = "adulti", string? guidelines = "linee", string? avoid = "temi", int? formatId = null)
        => new(audience, guidelines, avoid, formatId);

    private static string Long(char c, int length) => new(c, length);

    // ---- Create ----

    [Fact]
    public async Task Create_WithEditorial_StoresTrimmedValuesAndFormatInASingleSave()
    {
        var format = await AddFormatAsync();

        var channel = await _service.CreateAsync(
            "Nuovo", ChannelPlatform.YouTube, "Tech", null, "it",
            Settings("  adulti  ", " tono pratico ", "  politica ", format.Id));

        Assert.Equal(("adulti", "tono pratico", "politica"), (channel.Audience, channel.Guidelines, channel.AvoidTopics));
        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.Equal(1, _channels.AddCalls);
        Assert.Equal(0, _channels.UpdateCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_NullOrBlankEditorial_BecomesEmptyStrings(string? blank)
    {
        var channel = await _service.CreateAsync(
            "Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", Settings(blank, blank, blank));

        Assert.Equal((string.Empty, string.Empty, string.Empty),
            (channel.Audience, channel.Guidelines, channel.AvoidTopics));
        Assert.Null(channel.DefaultFormatId);
    }

    [Fact]
    public async Task Create_AtMaxLengths_Succeeds()
    {
        var channel = await _service.CreateAsync(
            "Nuovo", ChannelPlatform.YouTube, "Tech", null, "it",
            Settings(
                Long('a', Channel.AudienceMaxLength),
                Long('g', Channel.GuidelinesMaxLength),
                Long('t', Channel.AvoidTopicsMaxLength)));

        Assert.Equal(Channel.AudienceMaxLength, channel.Audience.Length);
        Assert.Equal(Channel.GuidelinesMaxLength, channel.Guidelines.Length);
        Assert.Equal(Channel.AvoidTopicsMaxLength, channel.AvoidTopics.Length);
    }

    [Theory]
    [InlineData(nameof(Channel.Audience))]
    [InlineData(nameof(Channel.Guidelines))]
    [InlineData(nameof(Channel.AvoidTopics))]
    public async Task Create_OverMaxLength_ThrowsOnFieldAndSavesNothing(string field)
    {
        var settings = OverLimit(field);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", settings));

        Assert.Equal(field, ex.Field);
        Assert.Equal(0, _channels.AddCalls);
        Assert.Equal(0, _channels.Count);
    }

    [Fact]
    public async Task Create_EditorialErrorIsReportedBeforeFormatError()
    {
        var inactive = await AddFormatAsync(isActive: false);
        var settings = Settings(audience: Long('a', Channel.AudienceMaxLength + 1), formatId: inactive.Id);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", settings));

        Assert.Equal(nameof(Channel.Audience), ex.Field);
    }

    [Fact]
    public async Task Create_WithInactiveFormatAndValidEditorial_StillRejectsFormat()
    {
        var inactive = await AddFormatAsync(isActive: false);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync(
                "Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", Settings(formatId: inactive.Id)));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(0, _channels.Count);
    }

    // ---- Update ----

    [Fact]
    public async Task Update_SetsEditorialAndFormatTogetherInASingleSave()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");

        var result = await _service.UpdateAsync(
            channel.Id, "Rinominato", "Altra nicchia", "tono", "en",
            Settings(" adulti ", " linee ", " temi ", format.Id));

        Assert.Equal(("Rinominato", "Altra nicchia", "tono", "en"), (result.Name, result.Niche, result.Tone, result.Language));
        Assert.Equal(("adulti", "linee", "temi"), (result.Audience, result.Guidelines, result.AvoidTopics));
        Assert.Equal(format.Id, result.DefaultFormatId);
        Assert.Equal(1, _channels.UpdateCalls);
    }

    [Fact]
    public async Task Update_BlankValues_ClearTheFields()
    {
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings());

        var result = await _service.UpdateAsync(
            channel.Id, "Canale", "Tech", null, "it", Settings(null, "  ", string.Empty));

        Assert.Equal((string.Empty, string.Empty, string.Empty),
            (result.Audience, result.Guidelines, result.AvoidTopics));
    }

    [Fact]
    public async Task Update_RepassingCurrentValues_KeepsThemWhenChangingOnlyAnotherField()
    {
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings());

        var result = await _service.UpdateAsync(
            channel.Id, "Rinominato", "Tech", null, "it",
            Settings(channel.Audience, channel.Guidelines, channel.AvoidTopics, channel.DefaultFormatId));

        Assert.Equal("Rinominato", result.Name);
        Assert.Equal(("adulti", "linee", "temi"), (result.Audience, result.Guidelines, result.AvoidTopics));
    }

    [Theory]
    [InlineData(nameof(Channel.Audience))]
    [InlineData(nameof(Channel.Guidelines))]
    [InlineData(nameof(Channel.AvoidTopics))]
    public async Task Update_OverMaxLength_ThrowsAndChangesNothing(string field)
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings(formatId: format.Id));
        var updatesBefore = _channels.UpdateCalls;

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.UpdateAsync(channel.Id, "Cambiato", "Altra", null, "en", OverLimit(field)));

        Assert.Equal(field, ex.Field);
        Assert.Equal(("Canale", "Tech", "it"), (channel.Name, channel.Niche, channel.Language));
        Assert.Equal(("adulti", "linee", "temi"), (channel.Audience, channel.Guidelines, channel.AvoidTopics));
        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.Equal(updatesBefore, _channels.UpdateCalls);
    }

    [Fact]
    public async Task Update_EditorialErrorIsReportedBeforeFormatError()
    {
        var inactive = await AddFormatAsync(isActive: false);
        var channel = _channels.AddChannel("Canale");

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.UpdateAsync(
                channel.Id, "Canale", "Tech", null, "it",
                Settings(avoid: Long('x', Channel.AvoidTopicsMaxLength + 1), formatId: inactive.Id)));

        Assert.Equal(nameof(Channel.AvoidTopics), ex.Field);
    }

    [Fact]
    public async Task Update_EditingEditorialWhileStoredFormatIsDeactivated_KeepsTheReference()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings(formatId: format.Id));
        format.SetActive(false, _time.Now);

        var result = await _service.UpdateAsync(
            channel.Id, "Canale", "Tech", null, "it", Settings("nuovo pubblico", "g", "t", format.Id));

        Assert.Equal(format.Id, result.DefaultFormatId);
        Assert.Equal("nuovo pubblico", result.Audience);
        Assert.False(format.IsActive);
    }

    [Fact]
    public async Task Update_NullFormatInSettings_ClearsFormatExplicitly()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings(formatId: format.Id));

        var result = await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings(formatId: null));

        Assert.Null(result.DefaultFormatId);
        Assert.Equal("adulti", result.Audience);
    }

    [Fact]
    public async Task Update_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(999, "Canale", "Tech", null, "it", Settings()));
    }

    // ---- Compatibilità: le altre firme non toccano il contesto ----

    [Fact]
    public async Task OtherUpdateOverloads_PreserveEditorialContext()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", Settings(formatId: format.Id));

        await _service.UpdateAsync(channel.Id, "Uno", "Tech", null, "it");
        await _service.UpdateAsync(channel.Id, "Due", "Tech", null, "it", format.Id);
        await _service.SetActiveAsync(channel.Id, false);

        Assert.Equal(("adulti", "linee", "temi"), (channel.Audience, channel.Guidelines, channel.AvoidTopics));
        Assert.Equal(format.Id, channel.DefaultFormatId);
    }

    [Fact]
    public async Task SetEditorialContext_StillValidatesLikeBefore()
    {
        var channel = _channels.AddChannel("Canale");

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.SetEditorialContextAsync(
                channel.Id, Long('a', Channel.AudienceMaxLength + 1), null, null, null));

        Assert.Equal(nameof(Channel.Audience), ex.Field);
    }

    // ---- Persistenza reale ----

    [Fact]
    public async Task EditorialContext_RoundTripsThroughTheDatabaseAtMaxLengths()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ContentDbContext>().UseSqlite(connection).Options;

        int channelId;
        await using (var db = new ContentDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var formats = new GenerationFormatStore(db);
            var service = new ChannelService(new ChannelStore(db), formats, _time);
            var format = await new GenerationFormatService(formats, _time).CreateAsync("Breve", 2, 3, 3, 10, 30, 0, null);

            var created = await service.CreateAsync(
                "Canale", ChannelPlatform.YouTube, "Tech", null, "it",
                Settings(
                    Long('a', Channel.AudienceMaxLength),
                    Long('g', Channel.GuidelinesMaxLength),
                    Long('t', Channel.AvoidTopicsMaxLength),
                    format.Id));
            channelId = created.Id;

            // Solo il nome cambia: i valori correnti vengono ripassati, come fa la form.
            await service.UpdateAsync(
                channelId, "Rinominato", "Tech", null, "it",
                Settings(created.Audience, created.Guidelines, created.AvoidTopics, created.DefaultFormatId));
        }

        await using var verify = new ContentDbContext(options);
        var saved = await new ChannelStore(verify).GetByIdAsync(channelId);

        Assert.NotNull(saved);
        Assert.Equal("Rinominato", saved.Name);
        Assert.Equal(Channel.AudienceMaxLength, saved.Audience.Length);
        Assert.Equal(Channel.GuidelinesMaxLength, saved.Guidelines.Length);
        Assert.Equal(Channel.AvoidTopicsMaxLength, saved.AvoidTopics.Length);
        Assert.NotNull(saved.DefaultFormatId);
    }

    private static ChannelEditorialSettings OverLimit(string field) => field switch
    {
        nameof(Channel.Audience) => Settings(audience: Long('x', Channel.AudienceMaxLength + 1)),
        nameof(Channel.Guidelines) => Settings(guidelines: Long('x', Channel.GuidelinesMaxLength + 1)),
        _ => Settings(avoid: Long('x', Channel.AvoidTopicsMaxLength + 1))
    };

    private async Task<GenerationFormat> AddFormatAsync(bool isActive = true)
    {
        var format = new GenerationFormat("Formato", 2, 3, 3, 10, 30, 0, string.Empty, _time.Now);
        if (!isActive)
        {
            format.SetActive(false, _time.Now);
        }

        await _formats.AddAsync(format);
        return format;
    }
}
