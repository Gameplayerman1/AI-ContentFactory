using ContentFactory.Core.Scripting;

namespace ContentFactory.Core.Formats;

public class GenerationFormatService
{
    private readonly IGenerationFormatStore _store;
    private readonly TimeProvider _timeProvider;

    public GenerationFormatService(IGenerationFormatStore store, TimeProvider timeProvider)
    {
        _store = store;
        _timeProvider = timeProvider;
    }

    public Task<IReadOnlyList<GenerationFormat>> ListAsync(CancellationToken cancellationToken = default)
        => _store.ListAsync(cancellationToken);

    public Task<GenerationFormat?> GetAsync(int id, CancellationToken cancellationToken = default)
        => _store.GetByIdAsync(id, cancellationToken);

    /// <exception cref="GenerationFormatValidationException">Dati non validi o nome duplicato.</exception>
    public async Task<GenerationFormat> CreateAsync(
        string? name, int minScenes, int maxScenes, int minSceneSeconds, int maxSceneSeconds,
        int maxTotalSeconds, int hookTargetSeconds, string? instructions,
        CancellationToken cancellationToken = default)
    {
        var (n, i) = Validate(
            name, minScenes, maxScenes, minSceneSeconds, maxSceneSeconds, maxTotalSeconds,
            hookTargetSeconds, instructions);

        if (await _store.NameExistsAsync(n, null, cancellationToken))
        {
            throw GenerationFormatValidationException.DuplicateName();
        }

        var format = new GenerationFormat(
            n, minScenes, maxScenes, minSceneSeconds, maxSceneSeconds, maxTotalSeconds,
            hookTargetSeconds, i, Now());
        await _store.AddAsync(format, cancellationToken);
        return format;
    }

    /// <exception cref="GenerationFormatValidationException">Dati non validi o nome duplicato.</exception>
    /// <exception cref="KeyNotFoundException">Formato inesistente.</exception>
    public async Task<GenerationFormat> UpdateAsync(
        int id, string? name, int minScenes, int maxScenes, int minSceneSeconds, int maxSceneSeconds,
        int maxTotalSeconds, int hookTargetSeconds, string? instructions,
        CancellationToken cancellationToken = default)
    {
        var format = await GetExistingAsync(id, cancellationToken);
        var (n, i) = Validate(
            name, minScenes, maxScenes, minSceneSeconds, maxSceneSeconds, maxTotalSeconds,
            hookTargetSeconds, instructions);

        if (await _store.NameExistsAsync(n, id, cancellationToken))
        {
            throw GenerationFormatValidationException.DuplicateName();
        }

        format.Update(
            n, minScenes, maxScenes, minSceneSeconds, maxSceneSeconds, maxTotalSeconds,
            hookTargetSeconds, i, Now());
        await _store.UpdateAsync(format, cancellationToken);
        return format;
    }

    /// <exception cref="KeyNotFoundException">Formato inesistente.</exception>
    public async Task<GenerationFormat> SetActiveAsync(
        int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var format = await GetExistingAsync(id, cancellationToken);
        format.SetActive(isActive, Now());
        await _store.UpdateAsync(format, cancellationToken);
        return format;
    }

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;

    private async Task<GenerationFormat> GetExistingAsync(int id, CancellationToken cancellationToken)
        => await _store.GetByIdAsync(id, cancellationToken)
           ?? throw new KeyNotFoundException($"Formato {id} non trovato.");

    private static (string Name, string Instructions) Validate(
        string? name, int minScenes, int maxScenes, int minSceneSeconds, int maxSceneSeconds,
        int maxTotalSeconds, int hookTargetSeconds, string? instructions)
    {
        var trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            throw new GenerationFormatValidationException(nameof(GenerationFormat.Name), "Il nome è obbligatorio.");
        }

        if (trimmedName.Length > GenerationFormat.NameMaxLength)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.Name),
                $"Il nome non può superare {GenerationFormat.NameMaxLength} caratteri.");
        }

        var trimmedInstructions = instructions?.Trim() ?? string.Empty;
        if (trimmedInstructions.Length > GenerationFormat.InstructionsMaxLength)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.Instructions),
                $"Le istruzioni non possono superare {GenerationFormat.InstructionsMaxLength} caratteri.");
        }

        // Limiti assoluti: sono quelli di Script e Scene, mai ridefiniti qui.
        if (minScenes < 1 || minScenes > Script.MaxScenes)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MinScenes), $"Il minimo di scene deve essere tra 1 e {Script.MaxScenes}.");
        }

        if (maxScenes < minScenes || maxScenes > Script.MaxScenes)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MaxScenes),
                $"Il massimo di scene deve essere tra il minimo ({minScenes}) e {Script.MaxScenes}.");
        }

        if (minSceneSeconds < Scene.MinDurationSeconds || minSceneSeconds > Scene.MaxDurationSeconds)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MinSceneSeconds),
                $"La durata minima di una scena deve essere tra {Scene.MinDurationSeconds} e {Scene.MaxDurationSeconds} secondi.");
        }

        if (maxSceneSeconds < minSceneSeconds || maxSceneSeconds > Scene.MaxDurationSeconds)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MaxSceneSeconds),
                $"La durata massima di una scena deve essere tra il minimo ({minSceneSeconds}) e {Scene.MaxDurationSeconds} secondi.");
        }

        // Coerenza interna: con il numero minimo di scene alla durata minima il totale deve restare nel limite.
        var minimumTotal = minScenes * minSceneSeconds;
        if (maxTotalSeconds < minimumTotal)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MaxTotalSeconds),
                $"La durata totale massima deve essere almeno {minimumTotal} secondi ({minScenes} scene da {minSceneSeconds} s).");
        }

        // Tetto massimo raggiungibile: tutte le scene possibili alla durata massima.
        var maximumTotal = Script.MaxScenes * Scene.MaxDurationSeconds;
        if (maxTotalSeconds > maximumTotal)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.MaxTotalSeconds),
                $"La durata totale massima non può superare {maximumTotal} secondi.");
        }

        if (hookTargetSeconds < 0)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.HookTargetSeconds), "L'obiettivo dell'hook non può essere negativo.");
        }

        if (hookTargetSeconds > maxTotalSeconds)
        {
            throw new GenerationFormatValidationException(
                nameof(GenerationFormat.HookTargetSeconds),
                $"L'obiettivo dell'hook non può superare la durata totale massima ({maxTotalSeconds} secondi).");
        }

        return (trimmedName, trimmedInstructions);
    }
}