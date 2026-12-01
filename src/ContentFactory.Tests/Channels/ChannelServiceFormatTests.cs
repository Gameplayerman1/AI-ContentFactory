using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using ContentFactory.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Tests.Channels;

public class ChannelServiceFormatTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeGenerationFormatStore _formats = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ChannelService _service;

    public ChannelServiceFormatTests()
    {
        _service = new ChannelService(_channels, _formats, _time);
    }

    // ---- Create ----

    [Fact]
    public async Task Create_WithoutFormat_LeavesNoFormat()
    {
        var channel = await _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", null);

        Assert.Null(channel.DefaultFormatId);
        Assert.Equal(1, _channels.AddCalls);
    }

    [Fact]
    public async Task Create_WithActiveFormat_StoresItInASingleSave()
    {
        var format = await AddFormatAsync();

        var channel = await _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);

        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.Equal(1, _channels.AddCalls);
        Assert.Equal(0, _channels.UpdateCalls);
        Assert.Equal(string.Empty, channel.Audience);
    }

    [Fact]
    public async Task Create_WithInactiveFormat_ThrowsOnFieldAndSavesNothing()
    {
        var format = await AddFormatAsync(isActive: false);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", format.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Contains(format.Name, ex.Message);
        Assert.Equal(0, _channels.Count);
    }

    [Fact]
    public async Task Create_WithUnknownFormat_ThrowsOnFieldAndSavesNothing()
    {
        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", 999));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(0, _channels.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Create_WithZeroOrNegativeFormat_ThrowsOnField(int formatId)
    {
        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.CreateAsync("Nuovo", ChannelPlatform.YouTube, "Tech", null, "it", formatId));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(0, _channels.Count);
    }

    [Fact]
    public async Task Create_OldSignature_StillWorksWithoutFormat()
    {
        var channel = await _service.CreateAsync("Nuovo", ChannelPlatform.TikTok, "Tech", null, "it");

        Assert.Null(channel.DefaultFormatId);
    }

    // ---- Update con formato ----

    [Fact]
    public async Task Update_SetsActiveFormat_InASingleSave()
    {
        var channel = _channels.AddChannel("Canale");
        var format = await AddFormatAsync();

        var result = await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);

        Assert.Equal(format.Id, result.DefaultFormatId);
        Assert.Equal(1, _channels.UpdateCalls);
    }

    [Fact]
    public async Task Update_ChangesToAnotherActiveFormat()
    {
        var first = await AddFormatAsync("Primo");
        var second = await AddFormatAsync("Secondo");
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", first.Id);

        var result = await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", second.Id);

        Assert.Equal(second.Id, result.DefaultFormatId);
    }

    [Fact]
    public async Task Update_WithNull_ClearsFormat()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);

        var result = await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", null);

        Assert.Null(result.DefaultFormatId);
    }

    [Fact]
    public async Task Update_KeepingStoredFormatThatWasDeactivated_PreservesReference()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);
        format.SetActive(false, _time.Now);

        var result = await _service.UpdateAsync(channel.Id, "Rinominato", "Altra nicchia", null, "it", format.Id);

        Assert.Equal(format.Id, result.DefaultFormatId);
        Assert.Equal("Rinominato", result.Name);
        Assert.False(format.IsActive); // nessuna riattivazione né sostituzione automatica
    }

    [Fact]
    public async Task Update_ChangingToInactiveFormat_ThrowsAndKeepsPreviousValues()
    {
        var active = await AddFormatAsync("Attivo");
        var inactive = await AddFormatAsync("Spento", isActive: false);
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", active.Id);
        var updatesBefore = _channels.UpdateCalls;

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.UpdateAsync(channel.Id, "Cambiato", "Altra", null, "en", inactive.Id));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(active.Id, channel.DefaultFormatId);
        Assert.Equal("Canale", channel.Name); // nessuna modifica parziale
        Assert.Equal("Tech", channel.Niche);
        Assert.Equal(updatesBefore, _channels.UpdateCalls);
    }

    [Fact]
    public async Task Update_ChangingToUnknownFormat_ThrowsAndKeepsPreviousFormat()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", 999));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Equal(format.Id, channel.DefaultFormatId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task Update_WithZeroOrNegativeFormat_Throws(int formatId)
    {
        var channel = _channels.AddChannel("Canale");

        var ex = await Assert.ThrowsAsync<ChannelValidationException>(
            () => _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", formatId));

        Assert.Equal(nameof(Channel.DefaultFormatId), ex.Field);
        Assert.Null(channel.DefaultFormatId);
    }

    [Fact]
    public async Task Update_WithFormat_KeepsEditorialContext()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.SetEditorialContextAsync(channel.Id, "adulti", "linee", "temi", null);

        var result = await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);

        Assert.Equal(("adulti", "linee", "temi"), (result.Audience, result.Guidelines, result.AvoidTopics));
        Assert.Equal(format.Id, result.DefaultFormatId);
    }

    [Fact]
    public async Task Update_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(999, "Canale", "Tech", null, "it", null));
    }

    [Fact]
    public async Task Update_OldSignature_DoesNotTouchFormat()
    {
        var format = await AddFormatAsync();
        var channel = _channels.AddChannel("Canale");
        await _service.UpdateAsync(channel.Id, "Canale", "Tech", null, "it", format.Id);

        var result = await _service.UpdateAsync(channel.Id, "Rinominato", "Tech", null, "it");

        Assert.Equal(format.Id, result.DefaultFormatId);
    }

    // ---- Persistenza reale ----

    [Fact]
    public async Task DeactivatedFormat_RemainsReferencedAfterEditingOtherChannelFields()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ContentDbContext>().UseSqlite(connection).Options;

        await using (var db = new ContentDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();

            var formatService = new GenerationFormatService(new GenerationFormatStore(db), _time);
            var channelService = new ChannelService(new ChannelStore(db), new GenerationFormatStore(db), _time);

            var format = await formatService.CreateAsync("Breve", 2, 3, 3, 10, 30, 0, null);
            var channel = await channelService.CreateAsync(
                "Canale", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);

            await formatService.SetActiveAsync(format.Id, false);

            await channelService.UpdateAsync(channel.Id, "Rinominato", "Tech", null, "it", format.Id);

            // Un altro formato inattivo è invece rifiutato.
            var other = await formatService.CreateAsync("Altro", 2, 3, 3, 10, 30, 0, null);
            await formatService.SetActiveAsync(other.Id, false);
            await Assert.ThrowsAsync<ChannelValidationException>(
                () => channelService.UpdateAsync(channel.Id, "Rinominato", "Tech", null, "it", other.Id));
        }

        await using var verify = new ContentDbContext(options);
        var saved = await new ChannelStore(verify).GetByIdAsync(1);

        Assert.NotNull(saved);
        Assert.Equal("Rinominato", saved.Name);
        Assert.NotNull(saved.DefaultFormatId);
    }

    private async Task<GenerationFormat> AddFormatAsync(string name = "Formato", bool isActive = true)
    {
        var format = new GenerationFormat(name, 2, 3, 3, 10, 30, 0, string.Empty, _time.Now);
        if (!isActive)
        {
            format.SetActive(false, _time.Now);
        }

        await _formats.AddAsync(format);
        return format;
    }
}
