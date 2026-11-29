using ContentFactory.Core.Visuals;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Visuals;

public class VisualProfileServiceTests
{
    private readonly FakeVisualProfileStore _store = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly VisualProfileService _service;

    public VisualProfileServiceTests()
    {
        _service = new VisualProfileService(_store, _time);
    }

    // ---- Create ----

    [Fact]
    public async Task Create_ValidData_SetsActiveTrimmedFieldsAndUtcDates()
    {
        var p = await _service.CreateAsync(
            "  Storybook  ", " children's book illustration ", " watercolor ", " pastel ", " soft light ", " blurry ");

        Assert.True(p.Id > 0);
        Assert.Equal("Storybook", p.Name);
        Assert.Equal("children's book illustration", p.Style);
        Assert.Equal("watercolor", p.Technique);
        Assert.Equal("pastel", p.Palette);
        Assert.Equal("soft light", p.Lighting);
        Assert.Equal("blurry", p.NegativePrompt);
        Assert.True(p.IsActive);
        Assert.Equal(_time.Now, p.CreatedAtUtc);
        Assert.Equal(_time.Now, p.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, p.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task Create_NullOptionalFields_SavedAsEmptyStrings()
    {
        var p = await _service.CreateAsync("Base", "style", null, null, null, null);

        Assert.Equal(string.Empty, p.Technique);
        Assert.Equal(string.Empty, p.Palette);
        Assert.Equal(string.Empty, p.Lighting);
        Assert.Equal(string.Empty, p.NegativePrompt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyName_Throws(string? name)
    {
        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync(name, "style", null, null, null, null));

        Assert.Equal(nameof(VisualProfile.Name), ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Create_EmptyStyle_Throws(string? style)
    {
        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync("Nome", style, null, null, null, null));

        Assert.Equal(nameof(VisualProfile.Style), ex.Field);
    }

    [Fact]
    public async Task Create_NameAtMaxLength_SucceedsAndAboveThrows()
    {
        var ok = await _service.CreateAsync(new string('a', VisualProfile.NameMaxLength), "style", null, null, null, null);
        Assert.Equal(VisualProfile.NameMaxLength, ok.Name.Length);

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync(new string('b', VisualProfile.NameMaxLength + 1), "style", null, null, null, null));
        Assert.Equal(nameof(VisualProfile.Name), ex.Field);
    }

    [Theory]
    [InlineData(nameof(VisualProfile.Style))]
    [InlineData(nameof(VisualProfile.Technique))]
    [InlineData(nameof(VisualProfile.Palette))]
    [InlineData(nameof(VisualProfile.Lighting))]
    public async Task Create_DescriptorTooLong_ThrowsWithField(string field)
    {
        var tooLong = new string('x', VisualProfile.DescriptorMaxLength + 1);
        var style = field == nameof(VisualProfile.Style) ? tooLong : "style";
        var technique = field == nameof(VisualProfile.Technique) ? tooLong : null;
        var palette = field == nameof(VisualProfile.Palette) ? tooLong : null;
        var lighting = field == nameof(VisualProfile.Lighting) ? tooLong : null;

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync("Nome", style, technique, palette, lighting, null));

        Assert.Equal(field, ex.Field);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_NegativePromptAtMaxLengthSucceedsAndAboveThrows()
    {
        var ok = await _service.CreateAsync(
            "Nome", "style", null, null, null, new string('n', VisualProfile.NegativePromptMaxLength));
        Assert.Equal(VisualProfile.NegativePromptMaxLength, ok.NegativePrompt.Length);

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync(
                "Altro", "style", null, null, null, new string('n', VisualProfile.NegativePromptMaxLength + 1)));
        Assert.Equal(nameof(VisualProfile.NegativePrompt), ex.Field);
    }

    [Theory]
    [InlineData("Storybook")]
    [InlineData("storybook")]
    [InlineData("  STORYBOOK ")]
    public async Task Create_DuplicateName_ThrowsIgnoringCase(string duplicate)
    {
        await _service.CreateAsync("Storybook", "style", null, null, null, null);

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.CreateAsync(duplicate, "style", null, null, null, null));

        Assert.Equal(nameof(VisualProfile.Name), ex.Field);
        Assert.Equal(1, _store.Count);
    }

    // ---- Get / List ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        Assert.Null(await _service.GetAsync(999));
    }

    [Fact]
    public async Task List_ReturnsProfilesOrderedByName()
    {
        await _service.CreateAsync("Zeta", "style", null, null, null, null);
        await _service.CreateAsync("alfa", "style", null, null, null, null);
        await _service.CreateAsync("Beta", "style", null, null, null, null);

        var list = await _service.ListAsync();

        Assert.Equal(new[] { "alfa", "Beta", "Zeta" }, list.Select(p => p.Name).ToArray());
    }

    // ---- Update ----

    [Fact]
    public async Task Update_ChangesFieldsAndUpdatedAt_KeepsActiveAndCreatedAt()
    {
        var p = await _service.CreateAsync("Vecchio", "style", "tech", "pal", "light", "neg");
        var created = p.CreatedAtUtc;
        _time.Advance(TimeSpan.FromMinutes(5));

        var updated = await _service.UpdateAsync(p.Id, "  Nuovo ", "new style", null, null, null, null);

        Assert.Equal("Nuovo", updated.Name);
        Assert.Equal("new style", updated.Style);
        Assert.Equal(string.Empty, updated.Technique);
        Assert.Equal(string.Empty, updated.NegativePrompt);
        Assert.True(updated.IsActive);
        Assert.Equal(created, updated.CreatedAtUtc);
        Assert.Equal(_time.Now, updated.UpdatedAtUtc);
        Assert.Equal(1, _store.UpdateCalls);
    }

    [Fact]
    public async Task Update_SameNameOfSameProfile_Succeeds()
    {
        var p = await _service.CreateAsync("Storybook", "style", null, null, null, null);

        var updated = await _service.UpdateAsync(p.Id, "STORYBOOK", "style 2", null, null, null, null);

        Assert.Equal("STORYBOOK", updated.Name);
    }

    [Fact]
    public async Task Update_NameOfAnotherProfile_ThrowsAndDoesNotSave()
    {
        await _service.CreateAsync("Primo", "style", null, null, null, null);
        var second = await _service.CreateAsync("Secondo", "style", null, null, null, null);

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.UpdateAsync(second.Id, "primo", "style", null, null, null, null));

        Assert.Equal(nameof(VisualProfile.Name), ex.Field);
        Assert.Equal(0, _store.UpdateCalls);
        Assert.Equal("Secondo", second.Name);
    }

    [Fact]
    public async Task Update_InvalidData_ThrowsAndDoesNotSave()
    {
        var p = await _service.CreateAsync("Nome", "style", null, null, null, null);

        var ex = await Assert.ThrowsAsync<VisualProfileValidationException>(
            () => _service.UpdateAsync(p.Id, "Nome", " ", null, null, null, null));

        Assert.Equal(nameof(VisualProfile.Style), ex.Field);
        Assert.Equal(0, _store.UpdateCalls);
    }

    [Fact]
    public async Task Update_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(999, "Nome", "style", null, null, null, null));
    }

    // ---- SetActive ----

    [Fact]
    public async Task SetActive_TogglesFlagAndUpdatesDate()
    {
        var p = await _service.CreateAsync("Nome", "style", null, null, null, null);
        _time.Advance(TimeSpan.FromMinutes(5));

        var off = await _service.SetActiveAsync(p.Id, false);
        Assert.False(off.IsActive);
        Assert.Equal(_time.Now, off.UpdatedAtUtc);

        var on = await _service.SetActiveAsync(p.Id, true);
        Assert.True(on.IsActive);
        Assert.Equal(2, _store.UpdateCalls);
    }

    [Fact]
    public async Task SetActive_UnknownId_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.SetActiveAsync(999, false));
    }
}