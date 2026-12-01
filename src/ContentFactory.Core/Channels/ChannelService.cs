using ContentFactory.Core.Formats;

namespace ContentFactory.Core.Channels;

public class ChannelService
{
    private readonly IChannelStore _store;
    private readonly IGenerationFormatStore _formatStore;
    private readonly TimeProvider _timeProvider;

    public ChannelService(IChannelStore store, IGenerationFormatStore formatStore, TimeProvider timeProvider)
    {
        _store = store;
        _formatStore = formatStore;
        _timeProvider = timeProvider;
    }

    public Task<IReadOnlyList<Channel>> ListAsync(
        CancellationToken cancellationToken = default)
        => _store.ListAsync(cancellationToken);

    public Task<Channel?> GetAsync(
        int id,
        CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    public Task<Channel> CreateAsync(
        string? name,
        ChannelPlatform platform,
        string? niche,
        string? tone,
        string? language,
        CancellationToken cancellationToken = default)
        => CreateAsync(name, platform, niche, tone, language, null, cancellationToken);

    /// <summary>Crea un canale con, facoltativamente, il formato di generazione predefinito (null = formato di sistema).</summary>
    /// <exception cref="ChannelValidationException">
    /// Dati non validi, nome duplicato, oppure formato (campo <c>DefaultFormatId</c>) inesistente o non attivo.
    /// </exception>
    public Task<Channel> CreateAsync(
        string? name,
        ChannelPlatform platform,
        string? niche,
        string? tone,
        string? language,
        int? defaultFormatId,
        CancellationToken cancellationToken = default)
        => CreateAsync(
            name, platform, niche, tone, language,
            new ChannelEditorialSettings(null, null, null, defaultFormatId), cancellationToken);

    /// <summary>
    /// Crea un canale con contesto editoriale e formato di generazione, in un unico salvataggio.
    /// Pubblico, linee guida e argomenti da evitare vuoti o nulli diventano stringhe vuote.
    /// </summary>
    /// <exception cref="ChannelValidationException">
    /// Dati non validi (anche del contesto editoriale), nome duplicato, oppure formato
    /// (campo <c>DefaultFormatId</c>) inesistente o non attivo.
    /// </exception>
    public async Task<Channel> CreateAsync(
        string? name,
        ChannelPlatform platform,
        string? niche,
        string? tone,
        string? language,
        ChannelEditorialSettings editorial,
        CancellationToken cancellationToken = default)
    {
        ValidatePlatform(platform);

        var (n, ni, t, l) = Validate(name, niche, tone, language);

        if (await _store.NameExistsAsync(platform, n, null, cancellationToken))
        {
            throw ChannelValidationException.DuplicateName();
        }

        var (a, g, av) = ValidateEditorial(editorial.Audience, editorial.Guidelines, editorial.AvoidTopics);
        await EnsureFormatSelectableAsync(editorial.DefaultFormatId, currentFormatId: null, cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var channel = new Channel(n, platform, ni, t, l, now);
        channel.SetEditorialContext(a, g, av, editorial.DefaultFormatId, now);

        await _store.AddAsync(channel, cancellationToken);
        return channel;
    }

    /// <summary>Aggiorna i dati base del canale; il contesto editoriale e il formato restano invariati.</summary>
    public async Task<Channel> UpdateAsync(
        int id,
        string? name,
        string? niche,
        string? tone,
        string? language,
        CancellationToken cancellationToken = default)
    {
        var channel = await GetExistingAsync(id, cancellationToken);
        var (n, ni, t, l) = Validate(name, niche, tone, language);

        if (await _store.NameExistsAsync(channel.Platform, n, id, cancellationToken))
        {
            throw ChannelValidationException.DuplicateName();
        }

        channel.Update(
            n, ni, t, l,
            _timeProvider.GetUtcNow().UtcDateTime);

        await _store.UpdateAsync(channel, cancellationToken);
        return channel;
    }

    /// <summary>
    /// Aggiorna i dati base e il formato di generazione predefinito in un unico salvataggio
    /// (null = nessun formato, quindi formato di sistema). Il contesto editoriale resta invariato.
    /// Un formato uguale a quello già salvato è sempre accettato, anche se nel frattempo è stato disattivato:
    /// il riferimento non viene perso né sostituito.
    /// </summary>
    /// <exception cref="ChannelValidationException">
    /// Dati non validi, nome duplicato, oppure nuovo formato (campo <c>DefaultFormatId</c>) inesistente o non attivo.
    /// </exception>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public Task<Channel> UpdateAsync(
        int id,
        string? name,
        string? niche,
        string? tone,
        string? language,
        int? defaultFormatId,
        CancellationToken cancellationToken = default)
        => UpdateCoreAsync(id, name, niche, tone, language, editorial: null, defaultFormatId, cancellationToken);

    /// <summary>
    /// Aggiorna in un unico salvataggio i dati base, il contesto editoriale e il formato di generazione.
    /// I valori sono quelli desiderati: pubblico, linee guida e argomenti da evitare nulli o vuoti
    /// <b>svuotano</b> il campo (chi vuole lasciarli invariati deve ripassare i valori correnti
    /// oppure usare l'overload senza contesto editoriale).
    /// Un formato uguale a quello già salvato è sempre accettato, anche se disattivato nel frattempo.
    /// </summary>
    /// <exception cref="ChannelValidationException">
    /// Dati non validi (anche del contesto editoriale), nome duplicato, oppure nuovo formato
    /// (campo <c>DefaultFormatId</c>) inesistente o non attivo. In tal caso non viene modificato nulla.
    /// </exception>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public Task<Channel> UpdateAsync(
        int id,
        string? name,
        string? niche,
        string? tone,
        string? language,
        ChannelEditorialSettings editorial,
        CancellationToken cancellationToken = default)
        => UpdateCoreAsync(id, name, niche, tone, language, editorial, editorial.DefaultFormatId, cancellationToken);

    // editorial == null: il contesto editoriale (pubblico, linee guida, argomenti) resta quello salvato.
    private async Task<Channel> UpdateCoreAsync(
        int id,
        string? name,
        string? niche,
        string? tone,
        string? language,
        ChannelEditorialSettings? editorial,
        int? defaultFormatId,
        CancellationToken cancellationToken)
    {
        var channel = await GetExistingAsync(id, cancellationToken);
        var (n, ni, t, l) = Validate(name, niche, tone, language);

        if (await _store.NameExistsAsync(channel.Platform, n, id, cancellationToken))
        {
            throw ChannelValidationException.DuplicateName();
        }

        // Tutte le verifiche prima di modificare l'entità tracciata.
        var (a, g, av) = editorial is { } e
            ? ValidateEditorial(e.Audience, e.Guidelines, e.AvoidTopics)
            : (channel.Audience, channel.Guidelines, channel.AvoidTopics);

        await EnsureFormatSelectableAsync(defaultFormatId, channel.DefaultFormatId, cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        channel.Update(n, ni, t, l, now);
        channel.SetEditorialContext(a, g, av, defaultFormatId, now);

        await _store.UpdateAsync(channel, cancellationToken);
        return channel;
    }

    private static (string Audience, string Guidelines, string AvoidTopics) ValidateEditorial(
        string? audience, string? guidelines, string? avoidTopics)
        => (
            Optional(audience, nameof(Channel.Audience), "Il pubblico", Channel.AudienceMaxLength),
            Optional(guidelines, nameof(Channel.Guidelines), "Le linee guida", Channel.GuidelinesMaxLength),
            Optional(avoidTopics, nameof(Channel.AvoidTopics), "Gli argomenti da evitare", Channel.AvoidTopicsMaxLength));

    /// <summary>
    /// Un formato può essere scelto solo se esiste ed è attivo. Fa eccezione il formato già salvato sul canale,
    /// che resta valido anche se disattivato (così non si perde il riferimento).
    /// </summary>
    private async Task EnsureFormatSelectableAsync(
        int? formatId, int? currentFormatId, CancellationToken cancellationToken)
    {
        if (formatId is not { } id)
        {
            return;
        }

        // 0 è riservato al formato di sistema (non persistito).
        if (id <= 0)
        {
            throw new ChannelValidationException(
                nameof(Channel.DefaultFormatId), "Il formato di generazione non è valido.");
        }

        if (id == currentFormatId)
        {
            return;
        }

        var format = await _formatStore.GetByIdAsync(id, cancellationToken);
        if (format is null)
        {
            throw new ChannelValidationException(
                nameof(Channel.DefaultFormatId), "Il formato di generazione selezionato non esiste.");
        }

        if (!format.IsActive)
        {
            throw new ChannelValidationException(
                nameof(Channel.DefaultFormatId),
                $"Il formato di generazione \"{format.Name}\" non è attivo: scegline un altro.");
        }
    }

    public async Task<Channel> SetActiveAsync(
        int id,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        var channel = await GetExistingAsync(id, cancellationToken);

        channel.SetActive(
            isActive,
            _timeProvider.GetUtcNow().UtcDateTime);

        await _store.UpdateAsync(channel, cancellationToken);
        return channel;
    }

    private async Task<Channel> GetExistingAsync(
        int id,
        CancellationToken cancellationToken)
        => await _store.GetByIdAsync(id, cancellationToken)
           ?? throw new KeyNotFoundException($"Canale {id} non trovato.");

    private static void ValidatePlatform(ChannelPlatform platform)
    {
        if (!Enum.IsDefined(platform))
        {
            throw new ChannelValidationException(
                nameof(Channel.Platform),
                "La piattaforma non è valida.");
        }
    }

    private static (string Name, string Niche, string Tone, string Language)
        Validate(string? name, string? niche, string? tone, string? language)
    {
        return (
            Required(name, nameof(Channel.Name), "Il nome", Channel.NameMaxLength),
            Required(niche, nameof(Channel.Niche), "La nicchia", Channel.NicheMaxLength),
            Optional(tone, nameof(Channel.Tone), "Il tono", Channel.ToneMaxLength),
            Required(language, nameof(Channel.Language), "La lingua", Channel.LanguageMaxLength));
    }

    private static string Required(
        string? value,
        string field,
        string label,
        int maxLength)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ChannelValidationException(field, $"{label} è obbligatorio.");
        }

        return CheckLength(trimmed, field, label, maxLength);
    }

    private static string Optional(
        string? value,
        string field,
        string label,
        int maxLength)
        => CheckLength(value?.Trim() ?? string.Empty, field, label, maxLength);

    private static string CheckLength(
        string value,
        string field,
        string label,
        int maxLength)
    {
        if (value.Length > maxLength)
        {
            throw new ChannelValidationException(
                field,
                $"{label} non può superare {maxLength} caratteri.");
        }

        return value;
    }

    /// <summary>Aggiorna pubblico, linee guida, argomenti da evitare e formato predefinito del canale.</summary>
    /// <exception cref="ChannelValidationException">Dati non validi.</exception>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public async Task<Channel> SetEditorialContextAsync(
        int id, string? audience, string? guidelines, string? avoidTopics, int? defaultFormatId,
        CancellationToken cancellationToken = default)
    {
        var channel = await GetExistingAsync(id, cancellationToken);

        var (a, g, t) = ValidateEditorial(audience, guidelines, avoidTopics);

        // 0 è riservato al formato di sistema (non persistito): non va memorizzato nel canale.
        if (defaultFormatId is <= 0)
        {
            throw new ChannelValidationException(
                nameof(Channel.DefaultFormatId), "Il formato predefinito non è valido.");
        }

        channel.SetEditorialContext(a, g, t, defaultFormatId, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(channel, cancellationToken);
        return channel;
    }
}