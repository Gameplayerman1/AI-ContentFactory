using ContentFactory.Core.Channels;

namespace ContentFactory.Core.Formats;

/// <summary>
/// Esito della risoluzione del formato di un canale: o un formato utilizzabile, oppure il motivo per cui non lo è.
/// </summary>
public sealed record FormatResolution(GenerationFormat? Format, string? Problem)
{
    public bool IsUsable => Format is not null;
}

/// <summary>
/// Regola unica per ottenere il formato di generazione di un canale, condivisa da accodamento ed esecuzione dei job.
/// Nessun fallback silenzioso: un formato configurato ma inesistente o non attivo non viene sostituito.
/// </summary>
public static class GenerationFormatResolver
{
    public static async Task<FormatResolution> ResolveAsync(
        Channel channel, IGenerationFormatStore store, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(store);

        // Nessun formato configurato → formato di sistema.
        if (channel.DefaultFormatId is not { } formatId)
        {
            return new FormatResolution(GenerationFormat.Default, null);
        }

        var format = await store.GetByIdAsync(formatId, cancellationToken);
        if (format is null)
        {
            return new FormatResolution(null, $"Il formato di generazione {formatId} del canale non esiste.");
        }

        if (!format.IsActive)
        {
            return new FormatResolution(null, $"Il formato di generazione \"{format.Name}\" del canale non è attivo.");
        }

        return new FormatResolution(format, null);
    }
}
