namespace ContentFactory.Core.Visuals;

public class VisualProfileService
{
    private readonly IVisualProfileStore _store;
    private readonly TimeProvider _timeProvider;

    public VisualProfileService(IVisualProfileStore store, TimeProvider timeProvider)
    {
        _store = store;
        _timeProvider = timeProvider;
    }

    public Task<IReadOnlyList<VisualProfile>> ListAsync(CancellationToken cancellationToken = default)
        => _store.ListAsync(cancellationToken);

    public Task<VisualProfile?> GetAsync(int id, CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    /// <exception cref="VisualProfileValidationException">Dati non validi o nome duplicato.</exception>
    public async Task<VisualProfile> CreateAsync(
        string? name, string? style, string? technique, string? palette, string? lighting,
        string? negativePrompt, CancellationToken cancellationToken = default)
    {
        var v = Validate(name, style, technique, palette, lighting, negativePrompt);

        if (await _store.NameExistsAsync(v.Name, null, cancellationToken))
        {
            throw VisualProfileValidationException.DuplicateName();
        }

        var profile = new VisualProfile(
            v.Name, v.Style, v.Technique, v.Palette, v.Lighting, v.NegativePrompt, Now());
        await _store.AddAsync(profile, cancellationToken);
        return profile;
    }

    /// <exception cref="VisualProfileValidationException">Dati non validi o nome duplicato.</exception>
    /// <exception cref="KeyNotFoundException">Profilo inesistente.</exception>
    public async Task<VisualProfile> UpdateAsync(
        int id, string? name, string? style, string? technique, string? palette, string? lighting,
        string? negativePrompt, CancellationToken cancellationToken = default)
    {
        var profile = await GetExistingAsync(id, cancellationToken);
        var v = Validate(name, style, technique, palette, lighting, negativePrompt);

        if (await _store.NameExistsAsync(v.Name, id, cancellationToken))
        {
            throw VisualProfileValidationException.DuplicateName();
        }

        profile.Update(v.Name, v.Style, v.Technique, v.Palette, v.Lighting, v.NegativePrompt, Now());
        await _store.UpdateAsync(profile, cancellationToken);
        return profile;
    }

    /// <exception cref="KeyNotFoundException">Profilo inesistente.</exception>
    public async Task<VisualProfile> SetActiveAsync(
        int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var profile = await GetExistingAsync(id, cancellationToken);
        profile.SetActive(isActive, Now());
        await _store.UpdateAsync(profile, cancellationToken);
        return profile;
    }

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;

    private async Task<VisualProfile> GetExistingAsync(int id, CancellationToken cancellationToken)
        => await _store.GetByIdAsync(id, cancellationToken)
           ?? throw new KeyNotFoundException($"Profilo visivo {id} non trovato.");

    private static (string Name, string Style, string Technique, string Palette, string Lighting, string NegativePrompt)
        Validate(string? name, string? style, string? technique, string? palette, string? lighting, string? negativePrompt)
    {
        return (
            Required(name, nameof(VisualProfile.Name), "Il nome", VisualProfile.NameMaxLength),
            Required(style, nameof(VisualProfile.Style), "Lo stile", VisualProfile.DescriptorMaxLength),
            Optional(technique, nameof(VisualProfile.Technique), "La tecnica", VisualProfile.DescriptorMaxLength),
            Optional(palette, nameof(VisualProfile.Palette), "La palette", VisualProfile.DescriptorMaxLength),
            Optional(lighting, nameof(VisualProfile.Lighting), "L'illuminazione", VisualProfile.DescriptorMaxLength),
            Optional(negativePrompt, nameof(VisualProfile.NegativePrompt), "Il negative prompt",
                VisualProfile.NegativePromptMaxLength));
    }

    private static string Required(string? value, string field, string label, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new VisualProfileValidationException(field, $"{label} è obbligatorio.");
        }

        return CheckLength(trimmed, field, label, maxLength);
    }

    private static string Optional(string? value, string field, string label, int maxLength)
        => CheckLength(value?.Trim() ?? string.Empty, field, label, maxLength);

    private static string CheckLength(string value, string field, string label, int maxLength)
    {
        if (value.Length > maxLength)
        {
            throw new VisualProfileValidationException(field, $"{label} non può superare {maxLength} caratteri.");
        }

        return value;
    }
}