using ContentFactory.Core.Visuals;

namespace ContentFactory.Web.ViewModels;

/// <summary>Rapporto tra la copia (snapshot) salvata nello script e il profilo visivo da cui deriva.</summary>
public enum ScriptVisualState
{
    /// <summary>Lo script non ha un profilo visivo (caso degli script esistenti e di quelli nuovi).</summary>
    NoProfile,

    /// <summary>La copia salvata coincide con il profilo attuale.</summary>
    UpToDate,

    /// <summary>Il profilo è stato modificato dopo l'assegnazione: lo script usa ancora la copia salvata.</summary>
    ProfileChanged,

    /// <summary>Il profilo è stato disattivato: lo script mantiene la copia salvata.</summary>
    ProfileDeactivated,

    /// <summary>Il profilo di origine non esiste più: lo script mantiene la copia salvata.</summary>
    ProfileNotFound
}

/// <param name="State">Stato della copia salvata rispetto al profilo di origine.</param>
/// <param name="CanEdit">Lo script non è approvato: profilo modificabile.</param>
/// <param name="CanReapply">Si può rifare la copia dal profilo di origine (modificabile e profilo ancora attivo).</param>
/// <param name="ShowApprovalReminder">Promemoria prima dell'approvazione: nessun profilo selezionato (solo avviso).</param>
/// <param name="AvailableProfiles">Profili attivi selezionabili, ordinati per nome.</param>
/// <param name="PreselectedProfileId">Profilo di origine, se è ancora selezionabile.</param>
public sealed record ScriptVisualInfo(
    ScriptVisualState State,
    bool CanEdit,
    bool CanReapply,
    bool ShowApprovalReminder,
    IReadOnlyList<VisualProfile> AvailableProfiles,
    int? PreselectedProfileId);
