using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Web.ViewModels;

public sealed record ScriptListViewModel(Idea Idea, IReadOnlyList<Script> Scripts);