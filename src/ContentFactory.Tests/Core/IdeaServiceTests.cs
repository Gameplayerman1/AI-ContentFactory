using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Ideas;

public class IdeaServiceTests
{
    private readonly FakeChannelStore _channels = new();
    private readonly FakeIdeaStore _ideas = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly IdeaService _service;
    private readonly Channel _channel;

    public IdeaServiceTests()
    {
        _service = new IdeaService(_ideas, _channels, _time);
        _channel = _channels.AddChannel();
    }

    // ---- Create ----

    [Fact]
    public async Task Create_ValidData_SetsNewStatusTrimmedFieldsAndUtcDates()
    {
        var idea = await _service.CreateAsync(_channel.Id, "  Titolo  ", "  Descrizione  ");

        Assert.True(idea.Id > 0);
        Assert.Equal(_channel.Id, idea.ChannelId);
        Assert.Equal("Titolo", idea.Title);
        Assert.Equal("Descrizione", idea.Description);
        Assert.Equal(IdeaStatus.New, idea.Status);
        Assert.Equal(_time.Now, idea.CreatedAtUtc);
        Assert.Equal(_time.Now, idea.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, idea.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task Create_NullDescription_SavesEmptyString()
    {
        var idea = await _service.CreateAsync(_channel.Id, "Titolo", null);

        Assert.Equal(string.Empty, idea.Description);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyTitle_Throws(string? title)
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateAsync(_channel.Id, title, "desc"));

        Assert.Equal(nameof(Idea.Title), ex.Field);
    }

    [Fact]
    public async Task Create_TitleAtMaxLength_Succeeds()
    {
        var idea = await _service.CreateAsync(_channel.Id, new string('a', Idea.TitleMaxLength), null);

        Assert.Equal(Idea.TitleMaxLength, idea.Title.Length);
    }

    [Fact]
    public async Task Create_TitleTooLong_Throws()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateAsync(_channel.Id, new string('a', Idea.TitleMaxLength + 1), null));

        Assert.Equal(nameof(Idea.Title), ex.Field);
    }

    [Fact]
    public async Task Create_DescriptionAtMaxLength_Succeeds()
    {
        var idea = await _service.CreateAsync(_channel.Id, "Titolo", new string('a', Idea.DescriptionMaxLength));

        Assert.Equal(Idea.DescriptionMaxLength, idea.Description.Length);
    }

    [Fact]
    public async Task Create_DescriptionTooLong_Throws()
    {
        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateAsync(_channel.Id, "Titolo", new string('a', Idea.DescriptionMaxLength + 1)));

        Assert.Equal(nameof(Idea.Description), ex.Field);
    }

    [Fact]
    public async Task Create_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.CreateAsync(999, "Titolo", null));
    }

    [Fact]
    public async Task Create_InactiveChannel_Throws()
    {
        var inactive = _channels.AddChannel("Spento", ChannelPlatform.TikTok, isActive: false);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.CreateAsync(inactive.Id, "Titolo", null));

        Assert.Equal(nameof(Idea.ChannelId), ex.Field);
    }

    // ---- Get / ListByChannel ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        Assert.Null(await _service.GetAsync(999));
    }

    [Fact]
    public async Task ListByChannel_ReturnsOnlyIdeasOfThatChannel()
    {
        var other = _channels.AddChannel("Altro", ChannelPlatform.Instagram);
        var mine = await _service.CreateAsync(_channel.Id, "Mia", null);
        await _service.CreateAsync(other.Id, "Non mia", null);

        var list = await _service.ListByChannelAsync(_channel.Id);

        var single = Assert.Single(list);
        Assert.Equal(mine.Id, single.Id);
    }

    [Fact]
    public async Task ListByChannel_UnknownChannel_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ListByChannelAsync(999));
    }

    // ---- Update ----

    [Fact]
    public async Task Update_ChangesTitleAndDescription_KeepsChannelAndStatus()
    {
        var idea = await _service.CreateAsync(_channel.Id, "Vecchio", "Vecchia");
        _time.Advance(TimeSpan.FromMinutes(5));

        var updated = await _service.UpdateAsync(idea.Id, "  Nuovo ", null);

        Assert.Equal("Nuovo", updated.Title);
        Assert.Equal(string.Empty, updated.Description);
        Assert.Equal(_channel.Id, updated.ChannelId);
        Assert.Equal(IdeaStatus.New, updated.Status);
        Assert.Equal(_time.Now, updated.UpdatedAtUtc);
        Assert.NotEqual(updated.CreatedAtUtc, updated.UpdatedAtUtc);
        Assert.Equal(1, _ideas.UpdateCalls);
    }

    [Fact]
    public async Task Update_InvalidTitle_ThrowsAndDoesNotSave()
    {
        var idea = await _service.CreateAsync(_channel.Id, "Titolo", null);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.UpdateAsync(idea.Id, " ", null));

        Assert.Equal(nameof(Idea.Title), ex.Field);
        Assert.Equal(0, _ideas.UpdateCalls);
    }

    [Fact]
    public async Task Update_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateAsync(999, "Titolo", null));
    }

    [Fact]
    public async Task Update_UsedIdea_Throws()
    {
        var idea = await CreateIdeaInStatusAsync(IdeaStatus.Used);
        var updatesBefore = _ideas.UpdateCalls;

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.UpdateAsync(idea.Id, "Nuovo", null));

        Assert.Equal(nameof(Idea.Status), ex.Field);
        Assert.Equal(updatesBefore, _ideas.UpdateCalls);
        Assert.Equal("Titolo", idea.Title);
    }

    // ---- SetStatus ----

    [Theory]
    [InlineData(IdeaStatus.New, IdeaStatus.Approved)]
    [InlineData(IdeaStatus.New, IdeaStatus.Rejected)]
    [InlineData(IdeaStatus.Approved, IdeaStatus.New)]
    [InlineData(IdeaStatus.Approved, IdeaStatus.Rejected)]
    [InlineData(IdeaStatus.Rejected, IdeaStatus.New)]
    [InlineData(IdeaStatus.Rejected, IdeaStatus.Approved)]
    [InlineData(IdeaStatus.Approved, IdeaStatus.Used)]
    public async Task SetStatus_AllowedTransition_ChangesStatusAndUpdatesDate(IdeaStatus from, IdeaStatus to)
    {
        var idea = await CreateIdeaInStatusAsync(from);
        _time.Advance(TimeSpan.FromMinutes(5));
        var updatesBefore = _ideas.UpdateCalls;

        var result = await _service.SetStatusAsync(idea.Id, to);

        Assert.Equal(to, result.Status);
        Assert.Equal(_time.Now, result.UpdatedAtUtc);
        Assert.Equal(updatesBefore + 1, _ideas.UpdateCalls);
    }

    [Theory]
    [InlineData(IdeaStatus.New)]
    [InlineData(IdeaStatus.Rejected)]
    public async Task SetStatus_ToUsedFromNotApproved_Throws(IdeaStatus from)
    {
        var idea = await CreateIdeaInStatusAsync(from);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.SetStatusAsync(idea.Id, IdeaStatus.Used));

        Assert.Equal(nameof(Idea.Status), ex.Field);
        Assert.Equal(from, idea.Status);
    }

    [Theory]
    [InlineData(IdeaStatus.New)]
    [InlineData(IdeaStatus.Approved)]
    [InlineData(IdeaStatus.Rejected)]
    public async Task SetStatus_FromUsed_Throws(IdeaStatus to)
    {
        var idea = await CreateIdeaInStatusAsync(IdeaStatus.Used);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.SetStatusAsync(idea.Id, to));

        Assert.Equal(nameof(Idea.Status), ex.Field);
        Assert.Equal(IdeaStatus.Used, idea.Status);
    }

    [Fact]
    public async Task SetStatus_SameStatus_DoesNothingAndDoesNotSave()
    {
        var idea = await CreateIdeaInStatusAsync(IdeaStatus.Approved);
        var updatedAt = idea.UpdatedAtUtc;
        var updatesBefore = _ideas.UpdateCalls;
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await _service.SetStatusAsync(idea.Id, IdeaStatus.Approved);

        Assert.Equal(IdeaStatus.Approved, result.Status);
        Assert.Equal(updatedAt, result.UpdatedAtUtc);
        Assert.Equal(updatesBefore, _ideas.UpdateCalls);
    }

    [Fact]
    public async Task SetStatus_UndefinedStatus_Throws()
    {
        var idea = await _service.CreateAsync(_channel.Id, "Titolo", null);

        var ex = await Assert.ThrowsAsync<IdeaValidationException>(
            () => _service.SetStatusAsync(idea.Id, (IdeaStatus)99));

        Assert.Equal(nameof(Idea.Status), ex.Field);
    }

    [Fact]
    public async Task SetStatus_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.SetStatusAsync(999, IdeaStatus.Approved));
    }

    // ---- Helper ----

    private async Task<Idea> CreateIdeaInStatusAsync(IdeaStatus status)
    {
        var idea = await _service.CreateAsync(_channel.Id, "Titolo", null);

        switch (status)
        {
            case IdeaStatus.New:
                break;
            case IdeaStatus.Approved:
                await _service.SetStatusAsync(idea.Id, IdeaStatus.Approved);
                break;
            case IdeaStatus.Rejected:
                await _service.SetStatusAsync(idea.Id, IdeaStatus.Rejected);
                break;
            case IdeaStatus.Used:
                await _service.SetStatusAsync(idea.Id, IdeaStatus.Approved);
                await _service.SetStatusAsync(idea.Id, IdeaStatus.Used);
                break;
        }

        return idea;
    }
}