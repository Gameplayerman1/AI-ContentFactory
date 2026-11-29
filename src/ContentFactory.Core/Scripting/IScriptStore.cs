namespace ContentFactory.Core.Scripting;

public interface IScriptStore
{
    /// <summary>Restituisce lo script con le scene ordinate per <see cref="Scene.Order"/>.</summary>
    Task<Script?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Solo intestazioni (senza scene), ordinate per data di creazione decrescente, poi Id decrescente.</summary>
    Task<IReadOnlyList<Script>> ListByIdeaAsync(int ideaId, CancellationToken cancellationToken = default);

    /// <summary>Script generato dal job indicato (solo intestazione, senza scene); null se non esiste.</summary>
    Task<Script?> FindBySourceJobAsync(int jobId, CancellationToken cancellationToken = default);

    /// <summary>Salva lo script insieme alle sue scene in un'unica operazione.</summary>
    Task AddAsync(Script script, CancellationToken cancellationToken = default);

    /// <remarks>
    /// Presuppone che lo script sia già tracciato (caricato tramite <see cref="GetByIdAsync"/>, quindi con le scene):
    /// salva in un'unica operazione le modifiche allo script e alle scene.
    /// </remarks>
    Task UpdateAsync(Script script, CancellationToken cancellationToken = default);
}