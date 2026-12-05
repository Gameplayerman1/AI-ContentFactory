namespace ContentFactory.Core.Scripting;

/// <summary>
/// Diagnostica temporanea della generazione degli script: riceve, a generazione conclusa (riuscita o no), la
/// traccia delle risposte originali del modello. Non influisce mai sulla generazione: il servizio ignora qualsiasi
/// errore sollevato da chi la implementa.
/// </summary>
public interface IScriptGenerationDiagnostics
{
    void Record(ScriptGenerationTrace trace);
}

/// <summary>
/// Risposte originali del modello per una generazione di script, raccolte in memoria dal servizio. Contiene solo
/// l'output del modello e gli identificativi necessari ad associarlo (idea, job, script): nessun prompt, nessun dato
/// del canale, nessuna configurazione.
/// </summary>
public sealed class ScriptGenerationTrace
{
    public ScriptGenerationTrace(int ideaId, int? jobId)
    {
        IdeaId = ideaId;
        JobId = jobId;
    }

    public int IdeaId { get; }

    public int? JobId { get; }

    /// <summary>Id dello script salvato (null se la generazione non è arrivata al salvataggio).</summary>
    public int? ScriptId { get; set; }

    /// <summary>"saved" oppure "failed: tipo di errore: messaggio".</summary>
    public string Outcome { get; set; } = "incomplete";

    /// <summary>Risposte della fase 1 (il secondo elemento esiste solo se c'è stato il nuovo tentativo di formato).</summary>
    public List<StoryResponseTrace> Story { get; } = new();

    /// <summary>Chiamate della fase 2, in ordine, comprese le richieste di correzione.</summary>
    public List<SceneCallTrace> SceneCalls { get; } = new();

    /// <summary>Descrizioni visive finali composte dal codice, una per scena.</summary>
    public List<FinalSceneTrace> FinalScenes { get; } = new();

    /// <summary>True se è stata registrata almeno una risposta del modello.</summary>
    public bool HasModelOutput => Story.Count > 0 || SceneCalls.Count > 0;
}

/// <param name="Attempt">1 = prima richiesta, 2 = nuovo tentativo dopo la verifica di formato.</param>
/// <param name="Response">Testo originale restituito dal modello (null se la chiamata è fallita).</param>
/// <param name="Error">Errore del provider, se la chiamata è fallita.</param>
public sealed record StoryResponseTrace(int Attempt, string? Response, string? Error);

/// <summary>Una chiamata della fase 2.</summary>
/// <param name="Scene">Numero della scena (da 1).</param>
/// <param name="Kind">"initial" oppure "correction".</param>
/// <param name="PresentSent">Soggetti presenti effettivamente indicati al modello (dopo la risoluzione dei nomi).</param>
/// <param name="Response">Testo originale restituito dal modello (null se la chiamata è fallita).</param>
/// <param name="Error">Errore del provider, se la chiamata è fallita.</param>
/// <param name="AbsentNames">Solo correzioni: nomi non presenti citati nella risposta originale.</param>
/// <param name="RepeatedShot">Solo correzioni: inquadratura ripetuta per la terza volta.</param>
/// <param name="OriginalResponse">Solo correzioni: la risposta che ha motivato la correzione.</param>
public sealed record SceneCallTrace(
    int Scene, string Kind, IReadOnlyList<string> PresentSent, string? Response, string? Error,
    IReadOnlyList<string>? AbsentNames = null, string? RepeatedShot = null, string? OriginalResponse = null);

public sealed record FinalSceneTrace(int Scene, string VisualDescription);
