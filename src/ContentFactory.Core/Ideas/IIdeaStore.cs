namespace ContentFactory.Core.Ideas;

public interface IIdeaStore
{
    Task<Idea?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Ordinate per data di creazione decrescente, poi Id decrescente.</summary>
    Task<IReadOnlyList<Idea>> ListByChannelAsync(int channelId, CancellationToken cancellationToken = default);

    Task AddAsync(Idea idea, CancellationToken cancellationToken = default);

    /// <summary>Salva tutte le idee in un'unica operazione: o vengono salvate tutte o nessuna.</summary>
    Task AddRangeAsync(IReadOnlyList<Idea> ideas, CancellationToken cancellationToken = default);

    /// <remarks>
    /// Presuppone che l'idea sia già tracciata (caricata tramite <see cref="GetByIdAsync"/>).
    /// </remarks>
    Task UpdateAsync(Idea idea, CancellationToken cancellationToken = default);
}