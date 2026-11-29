namespace ContentFactory.Core.Channels;

public class ChannelService
{
    private readonly IChannelStore _store;
    private readonly TimeProvider _timeProvider;

    public ChannelService(IChannelStore store, TimeProvider timeProvider)
    {
        _store = store;
        _timeProvider = timeProvider;
    }

    public Task<IReadOnlyList<Channel>> ListAsync(
        CancellationToken cancellationToken = default)
        => _store.ListAsync(cancellationToken);

    public Task<Channel?> GetAsync(
        int id,
        CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    public async Task<Channel> CreateAsync(
        string? name,
        ChannelPlatform platform,
        string? niche,
        string? tone,
        string? language,
        CancellationToken cancellationToken = default)
    {
        ValidatePlatform(platform);

        var (n, ni, t, l) = Validate(name, niche, tone, language);

        if (await _store.NameExistsAsync(platform, n, null, cancellationToken))
        {
            throw ChannelValidationException.DuplicateName();
        }

        var channel = new Channel(
            n, platform, ni, t, l,
            _timeProvider.GetUtcNow().UtcDateTime);

        await _store.AddAsync(channel, cancellationToken);
        return channel;
    }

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

        var a = Optional(audience, nameof(Channel.Audience), "Il pubblico", Channel.AudienceMaxLength);
        var g = Optional(guidelines, nameof(Channel.Guidelines), "Le linee guida", Channel.GuidelinesMaxLength);
        var t = Optional(avoidTopics, nameof(Channel.AvoidTopics), "Gli argomenti da evitare", Channel.AvoidTopicsMaxLength);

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