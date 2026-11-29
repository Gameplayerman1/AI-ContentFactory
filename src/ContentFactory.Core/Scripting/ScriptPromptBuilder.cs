using System.Globalization;
using System.Text;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

/// <summary>
/// Costruisce i prompt di generazione script. Funzione pura e generica: il contesto editoriale arriva dal canale,
/// la struttura dal formato. Nessuna regola specifica per nicchie, pubblici o piattaforme.
/// </summary>
public static class ScriptPromptBuilder
{
    private const double WordsPerSecond = 2.5;

    private const string SystemPrompt =
        "Sei uno sceneggiatore di video brevi. " +
        "Rispondi esclusivamente con un oggetto JSON conforme allo schema richiesto, senza testo aggiuntivo.";

    public static ScriptPrompt Build(Channel channel, Idea idea, GenerationFormat format)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(idea);
        ArgumentNullException.ThrowIfNull(format);

        var user = new StringBuilder();

        user.AppendLine("Crea lo script completo di un video breve a partire dall'idea indicata, " +
                        "rispettando il contesto editoriale e i vincoli di formato.");
        user.AppendLine();
        AppendEditorialContext(user, channel, idea);
        user.AppendLine();
        AppendFormatConstraints(user, channel, format);

        return new ScriptPrompt(SystemPrompt, user.ToString().TrimEnd());
    }

    private static void AppendEditorialContext(StringBuilder sb, Channel channel, Idea idea)
    {
        sb.AppendLine("CONTESTO EDITORIALE");
        AppendField(sb, "Canale", channel.Name);
        AppendField(sb, "Piattaforma di destinazione", channel.Platform.ToString());
        AppendField(sb, "Nicchia", channel.Niche);
        AppendField(sb, "Pubblico", channel.Audience);
        AppendField(sb, "Tono", channel.Tone);
        AppendField(sb, "Linee guida", channel.Guidelines);
        AppendField(sb, "Argomenti da evitare", channel.AvoidTopics);
        AppendField(sb, "Lingua dei testi (codice)", channel.Language);
        sb.AppendLine();
        sb.AppendLine("IDEA");
        AppendField(sb, "Titolo", idea.Title);
        AppendField(sb, "Descrizione", idea.Description);
    }

    private static void AppendFormatConstraints(StringBuilder sb, Channel channel, GenerationFormat format)
    {
        sb.AppendLine("VINCOLI DI FORMATO");
        sb.AppendLine("- Scrivi tutti i testi (titolo, hook, narrazione, descrizioni visive) nella lingua indicata.");
        sb.AppendLine($"- Titolo: massimo {Script.TitleMaxLength} caratteri.");
        sb.AppendLine($"- Hook: massimo {Script.HookMaxLength} caratteri.");

        if (format.HookTargetSeconds > 0)
        {
            var words = Math.Max(1, (int)Math.Round(format.HookTargetSeconds * WordsPerSecond));
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "- Hook: deve catturare l'attenzione e poter essere letto in circa {0} secondi " +
                "(indicativamente {1} parole). È un obiettivo indicativo, non un vincolo rigido.",
                format.HookTargetSeconds, words));
        }

        sb.AppendLine(format.MinScenes == format.MaxScenes
            ? $"- Numero di scene: esattamente {format.MinScenes}, in ordine cronologico."
            : $"- Numero di scene: da {format.MinScenes} a {format.MaxScenes}, in ordine cronologico.");

        sb.AppendLine(format.MinSceneSeconds == format.MaxSceneSeconds
            ? $"- Durata di ogni scena: {format.MinSceneSeconds} secondi (numero intero)."
            : $"- Durata di ogni scena: da {format.MinSceneSeconds} a {format.MaxSceneSeconds} secondi (numero intero).");

        sb.AppendLine($"- Durata totale delle scene: non superiore a {format.MaxTotalSeconds} secondi.");
        sb.AppendLine("- Ogni scena ha una narrazione (il testo letto dalla voce), " +
                      "una descrizione visiva (cosa si vede a schermo) e la durata in secondi.");

        if (!string.IsNullOrWhiteSpace(format.Instructions))
        {
            sb.AppendLine($"- Istruzioni aggiuntive di formato: {format.Instructions.Trim()}");
        }
    }

    // I campi vuoti o composti da soli spazi vengono omessi.
    private static void AppendField(StringBuilder sb, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.AppendLine($"{label}: {value.Trim()}");
        }
    }
}