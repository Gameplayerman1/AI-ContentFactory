using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Web.ViewModels;

/// <summary>
/// Per GenerateScript: Idea è l'idea di partenza. Per RenderVideo: Script è lo script del video.
/// Gli elementi possono essere null se non più disponibili.
/// </summary>
public sealed record JobDetailsViewModel(PipelineJob Job, Idea? Idea, Script? Script = null);