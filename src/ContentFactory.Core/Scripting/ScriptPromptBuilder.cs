using System.Globalization;
using System.Text;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;

namespace ContentFactory.Core.Scripting;

/// <summary>Dati della scena per cui si chiede la regia (fase 2).</summary>
/// <param name="Present">Nomi dei soggetti del cast presenti nella scena (solo nomi: i tratti li aggiunge il codice).</param>
/// <param name="Location">Nome breve del luogo della scena, se indicato.</param>
/// <param name="PreviousShot">Combinazione di inquadratura della scena precedente, se esiste (non il suo testo).</param>
/// <param name="PreviousLocation">Nome del luogo della scena precedente, se esiste (non il testo del suo ambiente).</param>
/// <param name="NextEvent">Evento della scena successiva, se esiste.</param>
/// <param name="AbsentNames">Correzione: nomi non presenti citati nella risposta precedente.</param>
/// <param name="RepeatedShot">Correzione: inquadratura già usata dalle due scene precedenti.</param>
public sealed record SceneDesignRequest(
    int Number, int Total, string Narration, string Event, IReadOnlyList<string> Present, string? Location,
    string? PreviousShot, string? PreviousLocation, string? NextEvent,
    IReadOnlyList<string>? AbsentNames = null, string? RepeatedShot = null);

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
        sb.AppendLine("- Scrivi tutti i testi (titolo, hook, narrazione e tutti i campi visivi) nella lingua indicata.");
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
        sb.AppendLine("- Ogni scena ha una narrazione (il testo letto dalla voce), la durata in secondi e " +
                      "l'evento visivo che la accompagna (vedi REGIA VISIVA).");

        if (!string.IsNullOrWhiteSpace(format.Instructions))
        {
            sb.AppendLine($"- Istruzioni aggiuntive di formato: {format.Instructions.Trim()}");
        }
    }

    /// <summary>
    /// Prompt della fase 2: regia di una singola scena. Contesto editoriale, i soli nomi dei soggetti presenti, la scena da
    /// progettare e, come riferimento, la scena precedente e il prossimo evento. Funzione pura e generica.
    /// </summary>
    public static ScriptPrompt BuildScene(
        Channel channel, Idea idea, IReadOnlyList<CastMember> cast, SceneDesignRequest scene)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(idea);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(scene);

        var user = new StringBuilder();

        user.AppendLine("Progetta l'immagine fissa di una scena di un video breve, rispettando il contesto editoriale.");
        user.AppendLine();
        AppendEditorialContext(user, channel, idea);
        user.AppendLine();

        // Solo i nomi dei soggetti presenti: i tratti non servono al modello, li aggiunge il codice.
        var present = (scene.Present ?? Array.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        user.AppendLine($"SCENA {scene.Number} DI {scene.Total}");
        AppendField(user, "Narrazione", scene.Narration);
        AppendField(user, "Evento da mostrare", scene.Event);
        AppendField(user, "Luogo", scene.Location);

        if (present.Count > 0)
        {
            user.AppendLine("Soggetti presenti (usa questi nomi esatti; i loro tratti sono già noti, non descriverli):");
            foreach (var name in present)
            {
                user.AppendLine($"- {name}");
            }
        }
        else
        {
            user.AppendLine("Soggetti presenti: nessuno.");
        }

        if (!string.IsNullOrWhiteSpace(scene.PreviousShot) || !string.IsNullOrWhiteSpace(scene.PreviousLocation))
        {
            var previous = new List<string>();
            if (!string.IsNullOrWhiteSpace(scene.PreviousShot))
            {
                previous.Add($"inquadratura \"{scene.PreviousShot.Trim()}\"");
            }

            if (!string.IsNullOrWhiteSpace(scene.PreviousLocation))
            {
                previous.Add($"luogo \"{scene.PreviousLocation.Trim()}\"");
            }

            user.AppendLine($"Scena precedente: {string.Join("; ", previous)}.");
        }

        AppendField(user, "Evento della scena successiva", scene.NextEvent);
        user.AppendLine();
        AppendSceneDirection(user);
        AppendCorrection(user, scene);

        return new ScriptPrompt(ScenePromptSystem, user.ToString().TrimEnd());
    }

    // Richiesta di correzione (al massimo una per scena): ripete la richiesta indicando solo l'anomalia riscontrata.
    private static void AppendCorrection(StringBuilder sb, SceneDesignRequest scene)
    {
        var absent = (scene.AbsentNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var repeated = !string.IsNullOrWhiteSpace(scene.RepeatedShot);
        if (absent.Count == 0 && !repeated)
        {
            return;
        }

        sb.AppendLine();
        sb.AppendLine("CORREZIONE");
        sb.AppendLine("La risposta precedente va rifatta per questo motivo:");
        if (absent.Count > 0)
        {
            sb.AppendLine($"- cita {string.Join(", ", absent)}, che non è visibile in questa scena: non nominarlo " +
                          "nei testi degli elementi.");
        }

        if (repeated)
        {
            sb.AppendLine($"- l'inquadratura \"{scene.RepeatedShot!.Trim()}\" è già stata usata dalle due scene " +
                          "precedenti: scegli un'altra combinazione se l'evento lo consente. Di questa risposta " +
                          "verrà usata solo l'inquadratura.");
        }
    }

    private const string ScenePromptSystem =
        "Sei il regista visivo di un video breve: progetti l'immagine di una singola scena. " +
        "Rispondi esclusivamente con un oggetto JSON conforme allo schema richiesto, senza testo aggiuntivo.";

    // Fase 1: istruzioni brevi e generiche (nessuna regola legata a un tipo di contenuto): cast ed evento di ogni scena.
    // Il prompt resta piccolo di proposito: con un modello di dimensioni ridotte poche regole decisive valgono più di molte.
    private static void AppendVisualDirection(StringBuilder sb)
    {
        sb.AppendLine("REGIA VISIVA");
        sb.AppendLine("Sei anche il regista: per ogni scena decidi che cosa si vede mentre la voce parla.");
        sb.AppendLine("- \"cast\": i soggetti, gli oggetti e i luoghi ricorrenti o centrali nella storia (personaggi, " +
                      "persone, prodotti, macchinari, il luogo o l'elemento principale…). Per ciascuno \"name\" (il nome " +
                      "usato in tutte le scene, sempre lo stesso) e da 2 a 4 \"identifyingTraits\": tratti visivi " +
                      "permanenti e concreti, utili a riconoscere il soggetto nelle immagini: forma, dimensioni, colori, " +
                      "materiali, segni o accessori che lo distinguono. Niente categorie generiche (non basta dire che " +
                      "cosa è), niente azioni o comportamenti, niente stati momentanei, niente caratteristiche che " +
                      "cambiano da una scena all'altra. Sono gli unici dettagli fisici: valgono per tutte le scene e " +
                      "non cambiano.");
        sb.AppendLine("- \"event\": ciò che si vede in questa scena, in una frase, fedele alla narrazione di questa stessa " +
                      "scena: stessi soggetti, stesse azioni e stessi esiti. Non sostituire un'azione con un'altra, non " +
                      "omettere un esito importante, non cambiare il significato. Non aggiungere gesti, espressioni, " +
                      "oggetti o luoghi che la narrazione non cita. Solo se la narrazione è un riassunto o un'idea " +
                      "astratta, scegli l'immagine concreta e riconoscibile che la rappresenta, senza alterarne il " +
                      "significato. Usa i nomi del cast e non anticipare né ripetere gli eventi di altre scene.");
        sb.AppendLine("- \"present\": i nomi esatti dei soggetti del cast che si vedono in questa scena, solo quelli " +
                      "(anche se la narrazione ne cita altri). Elenca per primi i soggetti centrali nell'evento di questa " +
                      "scena (chi compie o subisce l'azione), non necessariamente il protagonista della storia. " +
                      "\"location\": il nome breve del luogo della scena, uguale per scene nello stesso luogo.");
        sb.AppendLine("- Gli eventi si susseguono e fanno avanzare la storia: ogni scena mostra un cambiamento visibile " +
                      "rispetto alla precedente. Un percorso, un arrivo o una trasformazione si mostrano in momenti " +
                      "diversi, non tutti nella stessa scena.");
        sb.AppendLine("- Non inventare elementi che la storia non giustifica.");
    }

    // Fase 2: come progettare l'immagine di una scena. Le scelte sono chiuse (valori dello schema); il testo libero
    // descrive solo ciò che ogni soggetto fa. Istruzioni generiche, nessuna regola legata a un tipo di contenuto.
    private static void AppendSceneDirection(StringBuilder sb)
    {
        sb.AppendLine("REGIA DELLA SCENA");
        sb.AppendLine("Rispondi con tre campi:");
        sb.AppendLine("- \"shot\": l'inquadratura, con tre scelte. \"distance\": dettaglio = una parte o un oggetto; " +
                      "primo piano = un soggetto; piano medio = i soggetti con l'ambiente intorno; campo lungo = soggetti " +
                      "piccoli nell'ambiente; veduta d'insieme = domina l'ambiente (percorsi, forme, luoghi). " +
                      "\"angle\" e \"orientation\": come lo spettatore guarda la scena.");
        sb.AppendLine("- \"elements\": un elemento per ogni soggetto presente, nello stesso ordine in cui sono elencati. " +
                      "\"text\" dice solo orientamento, posa, gesto e bersaglio dell'azione (la parte del corpo o " +
                      "dell'oggetto coinvolta e il tipo di contatto), senza descrivere i tratti del soggetto e senza " +
                      "indicare a che distanza dallo spettatore si trova.");
        sb.AppendLine("- \"setting\": esclusivamente il luogo, l'ambiente e gli oggetti fissi pertinenti alla scena, in " +
                      "al massimo due frasi. Nessuna azione, nessuna descrizione dei personaggi o dei soggetti già " +
                      "descritti negli elementi, nessuna informazione su ciò che non è presente; non ripetere ciò che " +
                      "dicono gli elementi.");
        sb.AppendLine("Regole:");
        sb.AppendLine("- La narrazione è la fonte autorevole: l'evento ne è la traduzione visiva. Se l'evento è " +
                      "incompleto o in conflitto con la narrazione, prevale la narrazione.");
        sb.AppendLine("- Scegli l'inquadratura in base all'evento: dettaglio o emozione = più stretta; interazione tra " +
                      "soggetti = piano medio; movimento o percorso = più ampia. Se c'è una scena precedente, cambia " +
                      "inquadratura solo se l'evento lo richiede.");
        sb.AppendLine("- L'immagine mostra l'evento indicato, non un altro momento della storia. Pose e azioni sono " +
                      "coerenti tra loro e visibili; ogni soggetto ha un solo posto.");
        sb.AppendLine("- Non inventare elementi che la storia non giustifica e non nominare soggetti non presenti.");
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
