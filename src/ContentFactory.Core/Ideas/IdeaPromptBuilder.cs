using System.Text;
using ContentFactory.Core.Channels;

namespace ContentFactory.Core.Ideas;

/// <summary>Coppia di prompt (di sistema e utente) per la generazione di idee.</summary>
public sealed record IdeaPrompt(string System, string User);

/// <summary>
/// Costruisce i prompt di generazione idee. Funzione pura e generica: il contesto editoriale arriva
/// dal canale, nessuna regola specifica per nicchie, pubblici, toni o piattaforme.
/// </summary>
public static class IdeaPromptBuilder
{
    /// <summary>Lunghezza indicativa (non vincolante) delle descrizioni richieste al modello.</summary>
    public const int DescriptionTargetLength = 300;

    private const string SystemPrompt =
        "Sei un ideatore di contenuti per video brevi. " +
        "Rispondi esclusivamente con un oggetto JSON conforme allo schema richiesto, senza testo aggiuntivo.";

    public static IdeaPrompt Build(
        Channel channel, int count, string? hint, IReadOnlyList<string> existingTitles)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(existingTitles);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var sb = new StringBuilder();

        sb.AppendLine("Proponi nuove idee originali per video, coerenti con il contesto editoriale del canale indicato.");
        sb.AppendLine();
        sb.AppendLine("CONTESTO EDITORIALE");
        AppendField(sb, "Canale", channel.Name);
        AppendField(sb, "Piattaforma di destinazione", channel.Platform.ToString());
        AppendField(sb, "Nicchia", channel.Niche);
        AppendField(sb, "Pubblico", channel.Audience);
        AppendField(sb, "Tono", channel.Tone);
        AppendField(sb, "Linee guida", channel.Guidelines);
        AppendField(sb, "Argomenti da evitare", channel.AvoidTopics);
        AppendField(sb, "Lingua dei testi (codice)", channel.Language);

        var trimmedHint = hint?.Trim();
        if (!string.IsNullOrEmpty(trimmedHint))
        {
            sb.AppendLine();
            sb.AppendLine("INDICAZIONI AGGIUNTIVE");
            sb.AppendLine(trimmedHint);
        }

        var titles = existingTitles
            .Select(OneLine)
            .Where(t => t.Length > 0)
            .ToList();

        if (titles.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("IDEE GIÀ ESISTENTI (non riproporle e non proporne varianti molto simili)");
            foreach (var title in titles)
            {
                sb.AppendLine($"- {title}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("VINCOLI");
        sb.AppendLine($"- Numero di idee: esattamente {count}, diverse tra loro.");
        sb.AppendLine("- Scrivi titoli e descrizioni nella lingua indicata.");
        sb.AppendLine("- Rispetta pubblico, tono e linee guida indicati e non trattare gli argomenti da evitare.");
        sb.AppendLine($"- Titolo: massimo {Idea.TitleMaxLength} caratteri.");
        sb.AppendLine($"- Descrizione: una o due frasi, indicativamente al massimo {DescriptionTargetLength} caratteri.");

        return new IdeaPrompt(SystemPrompt, sb.ToString().TrimEnd());
    }

    // I campi vuoti o composti da soli spazi vengono omessi.
    private static void AppendField(StringBuilder sb, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.AppendLine($"{label}: {value.Trim()}");
        }
    }

    // Un titolo non deve poter spezzare l'elenco puntato.
    private static string OneLine(string value)
        => string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
