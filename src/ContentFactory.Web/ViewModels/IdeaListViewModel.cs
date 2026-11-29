using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Web.ViewModels;

public sealed record IdeaListViewModel(Channel Channel, IReadOnlyList<Idea> Ideas);