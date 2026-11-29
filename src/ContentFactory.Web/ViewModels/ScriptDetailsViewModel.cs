using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Web.ViewModels;

public sealed record ScriptDetailsViewModel(Script Script, Idea Idea);