using ContentFactory.Core.Channels;

namespace ContentFactory.Core.Ideas;

public class IdeaService
{
    private readonly IIdeaStore _store;
    private readonly IChannelStore _channelStore;
    private readonly TimeProvider _timeProvider;

    public IdeaService(IIdeaStore store, IChannelStore channelStore, TimeProvider timeProvider)
    {
        _store = store;
        _channelStore = channelStore;
        _timeProvider = timeProvider;
    }

    public Task<Idea?> GetAsync(int id, CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public async Task<IReadOnlyList<Idea>> ListByChannelAsync(
        int channelId, CancellationToken cancellationToken = default)
    {
        await GetExistingChannelAsync(channelId, cancellationToken);
        return await _store.ListByChannelAsync(channelId, cancellationToken);
    }

    /// <exception cref="IdeaValidationException">Dati non validi o canale disattivato.</exception>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public async Task<Idea> CreateAsync(
        int channelId, string? title, string? description,
        CancellationToken cancellationToken = default)
    {
        var (t, d) = Validate(title, description);

        var channel = await GetExistingChannelAsync(channelId, cancellationToken);
        if (!channel.IsActive)
        {
            throw new IdeaValidationException(nameof(Idea.ChannelId), "Il canale è disattivato.");
        }

        var idea = new Idea(channelId, t, d, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.AddAsync(idea, cancellationToken);
        return idea;
    }

    /// <summary>
    /// Crea più idee in un'unica operazione (tutte o nessuna), in stato Nuova.
    /// Tutte le bozze vengono validate prima di salvare. Le bozze il cui titolo esiste già nel canale
    /// (senza distinzione tra maiuscole e minuscole) o è ripetuto nell'elenco vengono saltate e contate:
    /// così un invio ripetuto non crea doppioni.
    /// </summary>
    /// <exception cref="IdeaValidationException">
    /// Nessuna bozza, dati non validi (campo <c>Ideas[i].Title</c> o <c>Ideas[i].Description</c>) o canale disattivato.
    /// In tal caso non viene salvato nulla.
    /// </exception>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    public async Task<CreateManyResult> CreateManyAsync(
        int channelId, IReadOnlyList<IdeaDraft> drafts, CancellationToken cancellationToken = default)
    {
        if (drafts is null || drafts.Count == 0)
        {
            throw new IdeaValidationException("Ideas", "Seleziona almeno un'idea da salvare.");
        }

        var validated = new List<(string Title, string Description)>(drafts.Count);
        for (var i = 0; i < drafts.Count; i++)
        {
            try
            {
                validated.Add(Validate(drafts[i].Title, drafts[i].Description));
            }
            catch (IdeaValidationException ex)
            {
                throw new IdeaValidationException($"Ideas[{i}].{ex.Field}", ex.Message);
            }
        }

        var channel = await GetExistingChannelAsync(channelId, cancellationToken);
        if (!channel.IsActive)
        {
            throw new IdeaValidationException(nameof(Idea.ChannelId), "Il canale è disattivato.");
        }

        var known = (await _store.ListByChannelAsync(channelId, cancellationToken))
            .Select(i => i.Title.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var toCreate = new List<Idea>();
        var skipped = 0;

        foreach (var (title, description) in validated)
        {
            if (!known.Add(title))
            {
                skipped++;
                continue;
            }

            toCreate.Add(new Idea(channelId, title, description, now));
        }

        if (toCreate.Count > 0)
        {
            await _store.AddRangeAsync(toCreate, cancellationToken);
        }

        return new CreateManyResult(toCreate, skipped);
    }

    /// <exception cref="IdeaValidationException">Dati non validi o idea già utilizzata.</exception>
    /// <exception cref="KeyNotFoundException">Idea inesistente.</exception>
    public async Task<Idea> UpdateAsync(
        int id, string? title, string? description,
        CancellationToken cancellationToken = default)
    {
        var idea = await GetExistingAsync(id, cancellationToken);

        if (idea.Status == IdeaStatus.Used)
        {
            throw new IdeaValidationException(nameof(Idea.Status), "Un'idea già utilizzata non può essere modificata.");
        }

        var (t, d) = Validate(title, description);

        idea.Update(t, d, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(idea, cancellationToken);
        return idea;
    }

    /// <exception cref="IdeaValidationException">Stato non valido o transizione non ammessa.</exception>
    /// <exception cref="KeyNotFoundException">Idea inesistente.</exception>
    public async Task<Idea> SetStatusAsync(
        int id, IdeaStatus status, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status))
        {
            throw new IdeaValidationException(nameof(Idea.Status), "Lo stato non è valido.");
        }

        var idea = await GetExistingAsync(id, cancellationToken);

        // Stato invariato: nessuna modifica, nessun salvataggio.
        if (idea.Status == status)
        {
            return idea;
        }

        EnsureTransitionAllowed(idea.Status, status);

        idea.SetStatus(status, _timeProvider.GetUtcNow().UtcDateTime);
        await _store.UpdateAsync(idea, cancellationToken);
        return idea;
    }

    private static void EnsureTransitionAllowed(IdeaStatus from, IdeaStatus to)
    {
        // Used è terminale.
        if (from == IdeaStatus.Used)
        {
            throw new IdeaValidationException(nameof(Idea.Status), "Un'idea già utilizzata non può cambiare stato.");
        }

        // Used si raggiunge solo da Approved.
        if (to == IdeaStatus.Used && from != IdeaStatus.Approved)
        {
            throw new IdeaValidationException(nameof(Idea.Status), "Solo un'idea approvata può essere segnata come utilizzata.");
        }
    }

    private async Task<Idea> GetExistingAsync(int id, CancellationToken cancellationToken)
        => await _store.GetByIdAsync(id, cancellationToken)
           ?? throw new KeyNotFoundException($"Idea {id} non trovata.");

    private async Task<Channel> GetExistingChannelAsync(int channelId, CancellationToken cancellationToken)
        => await _channelStore.GetByIdAsync(channelId, cancellationToken)
           ?? throw new KeyNotFoundException($"Canale {channelId} non trovato.");

    private static (string Title, string Description) Validate(string? title, string? description)
    {
        return (
            Required(title, nameof(Idea.Title), "Il titolo", Idea.TitleMaxLength),
            Optional(description, nameof(Idea.Description), "La descrizione", Idea.DescriptionMaxLength));
    }

    private static string Required(string? value, string field, string label, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new IdeaValidationException(field, $"{label} è obbligatorio.");
        }

        return CheckLength(trimmed, field, label, maxLength);
    }

    private static string Optional(string? value, string field, string label, int maxLength)
        => CheckLength(value?.Trim() ?? string.Empty, field, label, maxLength);

    private static string CheckLength(string value, string field, string label, int maxLength)
    {
        if (value.Length > maxLength)
        {
            throw new IdeaValidationException(field, $"{label} non può superare {maxLength} caratteri.");
        }

        return value;
    }
}