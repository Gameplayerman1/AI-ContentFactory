using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;

namespace ContentFactory.Core.Ideas;

/// <summary>Idea proposta dall'AI, non ancora salvata.</summary>
public sealed record IdeaProposal(string Title, string Description);

/// <summary>Proposte valide e numero di proposte scartate (non valide o duplicate).</summary>
public sealed record IdeaProposalResult(IReadOnlyList<IdeaProposal> Proposals, int DiscardedCount);

/// <summary>
/// Chiede all'AI proposte di idee per un canale. Non salva nulla: dipende solo da componenti di lettura,
/// il salvataggio delle proposte scelte dall'utente avviene separatamente (<see cref="IdeaService.CreateManyAsync"/>).
/// </summary>
public class IdeaGenerationService
{
    public const int MinCount = 1;
    public const int MaxCount = 10;
    public const int DefaultCount = 5;
    public const int HintMaxLength = 500;

    /// <summary>Quanti titoli esistenti (i più recenti) vengono indicati al modello per evitare ripetizioni.</summary>
    public const int ExistingTitlesInPrompt = 50;

    private const string ResponseSchema = """
        {
          "type": "object",
          "properties": {
            "ideas": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "title": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["title", "description"]
              }
            }
          },
          "required": ["ideas"]
        }
        """;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ITextGenerator _generator;
    private readonly ChannelService _channels;
    private readonly IdeaService _ideas;

    public IdeaGenerationService(ITextGenerator generator, ChannelService channels, IdeaService ideas)
    {
        _generator = generator;
        _channels = channels;
        _ideas = ideas;
    }

    /// <summary>Genera proposte di idee per il canale. Nessuna idea viene salvata.</summary>
    /// <param name="count">Numero di idee richieste (1-10).</param>
    /// <param name="hint">Indicazioni facoltative dell'utente (max 500 caratteri).</param>
    /// <exception cref="KeyNotFoundException">Canale inesistente.</exception>
    /// <exception cref="IdeaValidationException">Numero o indicazioni non validi, oppure canale disattivato.</exception>
    /// <exception cref="TextGenerationException">
    /// Errore del provider, JSON non interpretabile o nessuna proposta valida (nessun nuovo tentativo).
    /// </exception>
    public async Task<IdeaProposalResult> ProposeAsync(
        int channelId, int count, string? hint, CancellationToken cancellationToken = default)
    {
        if (count is < MinCount or > MaxCount)
        {
            throw new IdeaValidationException(
                "Count", $"Il numero di idee deve essere tra {MinCount} e {MaxCount}.");
        }

        var trimmedHint = hint?.Trim();
        if (trimmedHint is { Length: > HintMaxLength })
        {
            throw new IdeaValidationException(
                "Hint", $"Le indicazioni non possono superare {HintMaxLength} caratteri.");
        }

        var channel = await _channels.GetAsync(channelId, cancellationToken)
                      ?? throw new KeyNotFoundException($"Canale {channelId} non trovato.");

        if (!channel.IsActive)
        {
            throw new IdeaValidationException(nameof(Idea.ChannelId), "Il canale è disattivato.");
        }

        // Ordinate dalla più recente: nel prompt entrano solo le prime, ma il controllo dei duplicati le considera tutte.
        var existing = await _ideas.ListByChannelAsync(channelId, cancellationToken);
        var known = existing
            .Select(i => i.Title.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var prompt = IdeaPromptBuilder.Build(
            channel, count, trimmedHint,
            existing.Take(ExistingTitlesInPrompt).Select(i => i.Title).ToList());

        var json = await _generator.GenerateJsonAsync(
            prompt.System, prompt.User, ResponseSchema, cancellationToken);

        var generated = Parse(json);

        // Nessuna correzione dei valori: le proposte non valide o duplicate vengono scartate.
        var proposals = new List<IdeaProposal>();
        var discarded = 0;

        foreach (var item in generated.Ideas ?? new List<GeneratedIdea>())
        {
            var title = item.Title?.Trim() ?? string.Empty;
            var description = item.Description?.Trim() ?? string.Empty;

            var valid = title.Length is > 0 and <= Idea.TitleMaxLength
                        && description.Length <= Idea.DescriptionMaxLength;

            if (!valid || !known.Add(title))
            {
                discarded++;
                continue;
            }

            if (proposals.Count < count)
            {
                proposals.Add(new IdeaProposal(title, description));
            }
        }

        if (proposals.Count == 0)
        {
            throw new TextGenerationException("L'AI non ha prodotto idee valide. Riprova.");
        }

        return new IdeaProposalResult(proposals, discarded);
    }

    private static GeneratedIdeas Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<GeneratedIdeas>(json, JsonOptions)
                   ?? throw new TextGenerationException("La risposta del modello è vuota. Riprova.");
        }
        catch (JsonException ex)
        {
            throw new TextGenerationException("La risposta del modello non è un JSON valido. Riprova.", ex);
        }
    }

    private sealed record GeneratedIdeas(List<GeneratedIdea>? Ideas);

    private sealed record GeneratedIdea(string? Title, string? Description);
}
