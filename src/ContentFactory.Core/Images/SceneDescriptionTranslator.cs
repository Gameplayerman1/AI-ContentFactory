using System.Text.Json;
using ContentFactory.Core.Ai;

namespace ContentFactory.Core.Images;

/// <summary>
/// Traduce in inglese le descrizioni visive di tutte le scene di uno script (schema v4): catalogo dei soggetti con ID e,
/// per ogni scena, soggetti con azione, gruppi, oggetti, interazioni, ambiente, schema di colori, luce ed esclusioni.
/// Di norma una sola chiamata al generatore di testo; se la risposta non supera la validazione si fa <b>un solo</b> nuovo
/// tentativo, con gli errori specifici aggiunti al prompt. Gli errori del generatore (provider non raggiungibile,
/// timeout…) non vengono mai ritentati. Non salva nulla e non ripiega mai sul testo originale. Generico: nessuna regola
/// per nicchie o tipi di soggetto.
/// </summary>
public class SceneDescriptionTranslator
{
    /// <summary>Tentativi totali in caso di errore di validazione (il primo più un solo nuovo tentativo).</summary>
    public const int MaxAttempts = 2;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ITextGenerator _generator;

    public SceneDescriptionTranslator(ITextGenerator generator)
    {
        _generator = generator;
    }

    /// <exception cref="TextGenerationException">
    /// Errore del provider (subito, senza nuovo tentativo) oppure risposta non valida anche dopo il nuovo tentativo.
    /// </exception>
    public async Task<SceneDescriptionTranslation> TranslateAsync(
        IReadOnlyList<SceneDescriptionInput> scenes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        if (scenes.Count == 0)
        {
            throw new ArgumentException("Serve almeno una scena da tradurre.", nameof(scenes));
        }

        IReadOnlyList<string>? issues = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var prompt = SceneDescriptionTranslationPrompt.Build(scenes, issues);

            // Gli errori del generatore (infrastrutturali, timeout) si propagano senza nuovo tentativo.
            var json = await _generator.GenerateJsonAsync(
                prompt.System, prompt.User, SceneDescriptionTranslationPrompt.ResponseSchema, cancellationToken);

            var (result, found) = Evaluate(json, scenes);
            if (result is not null)
            {
                return result;
            }

            issues = found;
        }

        throw new TextGenerationException(
            "La traduzione delle descrizioni non è valida anche dopo un nuovo tentativo: " +
            string.Join("; ", issues!.Take(SceneDescriptionTranslationPrompt.MaxFeedbackIssues)) + ". Riprova.");
    }

    private static (SceneDescriptionTranslation? Result, IReadOnlyList<string> Issues) Evaluate(
        string json, IReadOnlyList<SceneDescriptionInput> scenes)
    {
        GeneratedTranslation? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<GeneratedTranslation>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return (null, new[] { $"The answer is not a valid JSON object that matches the schema ({ex.Message.TrimEnd('.')})" });
        }

        return parsed is null
            ? (null, new[] { "The answer is empty; return the complete JSON object" })
            : SceneTranslationValidator.Validate(parsed, scenes);
    }
}
