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
        "Sei uno sceneggiatore e un regista visivo di video brevi: non ti limiti a raccontare, ma decidi " +
        "concretamente come costruire ogni scena. " +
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
        user.AppendLine();
        AppendVisualDirection(user);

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
        sb.AppendLine("- Scrivi tutti i testi (titolo, hook, narrazione e tutti i campi di regia visiva) nella lingua indicata.");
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
        sb.AppendLine("- Ogni scena ha una narrazione (il testo letto dalla voce), la durata in secondi e la regia " +
                      "visiva di ciò che si vede a schermo (vedi REGIA VISIVA).");

        if (!string.IsNullOrWhiteSpace(format.Instructions))
        {
            sb.AppendLine($"- Istruzioni aggiuntive di formato: {format.Instructions.Trim()}");
        }
    }

    // Istruzioni di regia visiva: brevi e generiche, valide per qualsiasi canale e contenuto. Pubblico, tono, argomenti
    // e vincoli vengono dal contesto editoriale; qui non c'è alcuna regola legata a un tipo di contenuto. Il prompt
    // resta piccolo di proposito: con un modello di dimensioni ridotte poche regole decisive valgono più di molte.
    private static void AppendVisualDirection(StringBuilder sb)
    {
        sb.AppendLine("REGIA VISIVA");
        sb.AppendLine("Sei anche il regista: per ogni scena scegli un momento preciso della storia e decidi come si vede.");
        sb.AppendLine("- \"cast\": i soggetti ricorrenti o riconoscibili. Per ciascuno \"name\" (il nome usato nelle scene) e " +
                      "da 2 a 4 \"identifyingTraits\": tratti visivi distintivi, brevi e concreti. Il primo dice che cosa è " +
                      "il soggetto; gli altri sono colori, forme, materiali o accessori plausibili per quel tipo di soggetto. " +
                      "Sono gli unici dettagli fisici: valgono per tutte le scene e non cambiano.");
        sb.AppendLine("- \"event\": l'evento concreto che la scena mostra (chi o cosa fa, subisce o raggiunge qualcosa).");
        sb.AppendLine("- \"shot\": inquadratura e angolazione scelte per far capire quell'evento.");
        sb.AppendLine("- \"composition\": descrizione naturale e completa dell'immagine, in frasi: dove si trova ogni " +
                      "soggetto, la posa, cosa fa e come interagisce con gli altri (gesto, direzione dello sguardo). " +
                      "Chiama i soggetti con il loro nome del cast.");
        sb.AppendLine("- \"setting\": il luogo e come sono disposti i suoi elementi.");
        sb.AppendLine("Regole:");
        sb.AppendLine("- Ogni scena è un evento diverso che fa avanzare la storia: cambiano in modo visibile luogo, " +
                      "elementi, distanze o stato delle cose. Non ripetere inquadratura, ambiente o composizione della scena " +
                      "precedente senza motivo.");
        sb.AppendLine("- Mostra gli eventi importanti, non lasciarli solo nella narrazione: un percorso mostra partenza e " +
                      "direzione, una forma va resa leggibile, un arrivo mostra ciò che lo raggiunge.");
        sb.AppendLine("- Pose e azioni sono coerenti tra loro e con la narrazione; ogni elemento ha un solo posto " +
                      "(primo piano, centro o sfondo; sinistra o destra). Azioni e interazioni devono potersi vedere.");
        sb.AppendLine("- Ogni scena si capisce da sola, senza rimandi alle altre. Non inventare elementi che la storia non " +
                      "giustifica. I quattro campi di una scena restano sotto circa 1000 caratteri in totale.");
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
