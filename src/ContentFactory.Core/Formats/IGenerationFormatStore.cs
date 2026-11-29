namespace ContentFactory.Core.Formats;

public interface IGenerationFormatStore
{
    Task<GenerationFormat?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Tutti i formati, ordinati per nome.</summary>
    Task<IReadOnlyList<GenerationFormat>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Verifica se esiste un formato con lo stesso nome (case-insensitive), escludendo opzionalmente un id.</summary>
    Task<bool> NameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default);

    /// <exception cref="GenerationFormatValidationException">Nome già usato (anche in caso di concorrenza).</exception>
    Task AddAsync(GenerationFormat format, CancellationToken cancellationToken = default);

    /// <remarks>Presuppone che il formato sia già tracciato (caricato tramite <see cref="GetByIdAsync"/>).</remarks>
    /// <exception cref="GenerationFormatValidationException">Nome già usato (anche in caso di concorrenza).</exception>
    Task UpdateAsync(GenerationFormat format, CancellationToken cancellationToken = default);
}