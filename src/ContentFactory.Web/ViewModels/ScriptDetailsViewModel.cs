using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Web.ViewModels;

/// <param name="Images">Scene (per ordine) che hanno già un'immagine generata, con la data UTC del file.</param>
/// <param name="Visual">Profilo visivo dello script e azioni consentite.</param>
public sealed record ScriptDetailsViewModel(
    Script Script, Idea Idea, IReadOnlyDictionary<int, DateTime> Images, ScriptVisualInfo Visual);
