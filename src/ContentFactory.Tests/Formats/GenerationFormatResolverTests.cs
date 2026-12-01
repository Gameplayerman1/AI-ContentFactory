using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Tests.Fakes;

namespace ContentFactory.Tests.Formats;

public class GenerationFormatResolverTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly FakeGenerationFormatStore _store = new();
    private readonly Channel _channel = new("Canale", ChannelPlatform.YouTube, "Tech", string.Empty, "it", Now);

    [Fact]
    public async Task Resolve_NoDefaultFormat_ReturnsSystemDefault()
    {
        var result = await GenerationFormatResolver.ResolveAsync(_channel, _store);

        Assert.True(result.IsUsable);
        Assert.Null(result.Problem);
        Assert.Equal(GenerationFormat.Default.Name, result.Format!.Name);
        Assert.Equal(0, result.Format.Id);
    }

    [Fact]
    public async Task Resolve_ActiveFormat_ReturnsIt()
    {
        var format = await AddFormatAsync(isActive: true);
        SetFormat(format.Id);

        var result = await GenerationFormatResolver.ResolveAsync(_channel, _store);

        Assert.True(result.IsUsable);
        Assert.Same(format, result.Format);
        Assert.Null(result.Problem);
    }

    [Fact]
    public async Task Resolve_FormatNotFound_ReturnsProblemWithoutFallback()
    {
        SetFormat(999);

        var result = await GenerationFormatResolver.ResolveAsync(_channel, _store);

        Assert.False(result.IsUsable);
        Assert.Null(result.Format);
        Assert.Contains("999", result.Problem);
    }

    [Fact]
    public async Task Resolve_InactiveFormat_ReturnsProblemWithName()
    {
        var format = await AddFormatAsync(isActive: false);
        SetFormat(format.Id);

        var result = await GenerationFormatResolver.ResolveAsync(_channel, _store);

        Assert.False(result.IsUsable);
        Assert.Null(result.Format);
        Assert.Contains(format.Name, result.Problem);
    }

    [Fact]
    public async Task Resolve_NullArguments_Throw()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => GenerationFormatResolver.ResolveAsync(null!, _store));
        await Assert.ThrowsAsync<ArgumentNullException>(() => GenerationFormatResolver.ResolveAsync(_channel, null!));
    }

    private async Task<GenerationFormat> AddFormatAsync(bool isActive)
    {
        var format = new GenerationFormat("Formato di test", 2, 3, 3, 10, 30, 0, string.Empty, Now);
        if (!isActive)
        {
            format.SetActive(false, Now);
        }

        await _store.AddAsync(format);
        return format;
    }

    private void SetFormat(int formatId)
        => _channel.SetEditorialContext(string.Empty, string.Empty, string.Empty, formatId, Now);
}
