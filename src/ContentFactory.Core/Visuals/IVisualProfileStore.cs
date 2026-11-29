namespace ContentFactory.Core.Visuals;

public interface IVisualProfileStore
{
    Task<VisualProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Tutti i profili, ordinati per nome.</summary>
    Task<IReadOnlyList<VisualProfile>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Verifica se esiste un profilo con lo stesso nome (case-insensitive), escludendo opzionalmente un id.</summary>
    Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default);

    /// <exception cref="VisualProfileValidationException">Nome già usato (anche in caso di concorrenza).</exception>
    Task AddAsync(VisualProfile profile, CancellationToken cancellationToken = default);

    /// <remarks>Presuppone che il profilo sia già tracciato (caricato tramite <see cref="GetByIdAsync"/>).</remarks>
    /// <exception cref="VisualProfileValidationException">Nome già usato (anche in caso di concorrenza).</exception>
    Task UpdateAsync(VisualProfile profile, CancellationToken cancellationToken = default);
}