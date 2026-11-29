using ContentFactory.Core.Channels;

namespace ContentFactory.Web.ViewModels;

public class ChannelFormViewModel
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public ChannelPlatform? Platform { get; set; }
    public string? Niche { get; set; }
    public string? Tone { get; set; }
    public string? Language { get; set; }
}