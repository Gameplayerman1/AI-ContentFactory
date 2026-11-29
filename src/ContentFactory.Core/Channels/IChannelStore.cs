namespace ContentFactory.Core.Channels;

public interface IChannelStore
{
    Task<Channel?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Channel>> ListAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifica se esiste un canale con lo stesso nome (senza distinzione
    /// tra maiuscole e minuscole) sulla stessa piattaforma.
    /// È possibile escludere un ID durante la modifica.
    /// </summary>
    Task<bool> NameExistsAsync(
        ChannelPlatform platform,
        string name,
        int? excludeId,
        CancellationToken cancellationToken = default);

    /// <exception cref="ChannelValidationException">
    /// Il nome è già utilizzato sulla stessa piattaforma.
    /// </exception>
    Task AddAsync(
        Channel channel,
        CancellationToken cancellationToken = default);

    /// <exception cref="ChannelValidationException">
    /// Il nome è già utilizzato sulla stessa piattaforma.
    /// </exception>
    Task UpdateAsync(
        Channel channel,
        CancellationToken cancellationToken = default);
}