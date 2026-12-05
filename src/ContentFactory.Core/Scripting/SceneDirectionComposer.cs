namespace ContentFactory.Core.Scripting;

/// <summary>Soggetto ricorrente dello script (cast): identità visiva stabile, uguale in tutte le scene.</summary>
/// <param name="Name">Nome con cui il soggetto è chiamato nello script.</param>
/// <param name="IdentifyingTraits">
/// Da 2 a 4 tratti visivi distintivi e stabili (permanenti e concreti). Sono l'unica descrizione fisica
/// del soggetto: il codice li riutilizza identici in ogni scena in cui compare.
/// </param>
public sealed record CastMember(string Name, IReadOnlyList<string> IdentifyingTraits);

/// <summary>Inquadratura scelta dal modello: tre valori chiusi (vedi <see cref="SceneDirectionVocabulary"/>).</summary>
public sealed record SceneShot(string? Distance, string? Angle, string? Orientation)
{
    /// <summary>Costruisce l'inquadratura tenendo solo i valori ammessi dal vocabolario (gli altri diventano null).</summary>
    public static SceneShot FromModel(string? distance, string? angle, string? orientation) => new(
        SceneDirectionVocabulary.Match(SceneDirectionVocabulary.Distances, distance),
        SceneDirectionVocabulary.Match(SceneDirectionVocabulary.Angles, angle),
        SceneDirectionVocabulary.Match(SceneDirectionVocabulary.Orientations, orientation));

    private IEnumerable<string> Parts
        => new[] { Distance, Angle, Orientation }.Where(p => !string.IsNullOrWhiteSpace(p))!;

    public bool IsEmpty => !Parts.Any();

    public bool IsComplete
        => !string.IsNullOrWhiteSpace(Distance) && !string.IsNullOrWhiteSpace(Angle) && !string.IsNullOrWhiteSpace(Orientation);

    /// <summary>Testo dell'inquadratura ("piano medio, livello degli occhi, frontale"), solo con i valori validi.</summary>
    public string Text => string.Join(", ", Parts);

    /// <summary>Chiave della combinazione, solo se completa (serve a riconoscere inquadrature identiche).</summary>
    public string? Key => IsComplete ? $"{Distance}|{Angle}|{Orientation}".ToLowerInvariant() : null;
}

/// <summary>Un soggetto presente nella scena e che cosa fa. La profondità non la sceglie il modello: la assegna il composer.</summary>
/// <param name="Subject">Nome del soggetto del cast.</param>
/// <param name="Text">Orientamento, posa, gesto e bersaglio del soggetto (testo libero, senza i suoi tratti).</param>
public sealed record SceneElement(string? Subject, string? Text);

/// <summary>Regia visiva di una scena, nella forma prodotta dal modello.</summary>
/// <param name="Event">
/// Evento della scena: serve alla pianificazione e non compare nel testo salvato, salvo come ripiego quando la scena
/// non ha nessun soggetto da descrivere.
/// </param>
/// <param name="Shot">Inquadratura (può mancare).</param>
/// <param name="Present">Nomi dei soggetti del cast visibili nella scena, i centrali per primi: il composer ne rispetta l'ordine.</param>
/// <param name="Elements">Posizione e azione di ciascun soggetto presente.</param>
/// <param name="Setting">Luogo e disposizione dei suoi elementi.</param>
public sealed record DirectedScene(
    string Event, SceneShot? Shot, IReadOnlyList<string> Present, IReadOnlyList<SceneElement> Elements, string Setting)
{
    /// <summary>True se la regia non contiene nulla da comporre.</summary>
    public bool IsEmpty
        => string.IsNullOrWhiteSpace(Event)
           && (Shot is null || Shot.IsEmpty)
           && Present.Count == 0
           && Elements.Count == 0
           && string.IsNullOrWhiteSpace(Setting);
}

/// <summary>
/// Trasforma la regia di una scena in una <c>VisualDescription</c> continua. Funzione pura e deterministica,
/// indipendente dalla lingua (usa solo punteggiatura: tutte le parole vengono dal modello e dal vocabolario) e da
/// qualsiasi nicchia. Non tronca e non riassume mai: il controllo del limite di lunghezza spetta a chi la usa.
/// </summary>
/// <remarks>
/// Ordine: inquadratura, soggetti nell'ordine di <c>Present</c>, ambiente. Solo il primo soggetto riceve "in primo piano" (mai nelle vedute d'insieme). Ogni
/// soggetto presente ha una frase propria ("Nome (tratti) [in primo piano,] testo.") con i tratti del cast ripetuti
/// identici: i tratti compaiono solo lì, mai nell'inquadratura, nell'ambiente o nei soggetti non presenti. Più
/// soggetti possono avere la stessa profondità. Soggetti sconosciuti o non presenti e elementi duplicati vengono
/// scartati; un soggetto presente senza elemento ha comunque la sua frase (nome e tratti). L'evento non viene
/// scritto, salvo come ripiego se nessun soggetto è descritto.
/// </remarks>
public static class SceneDirectionComposer
{
    private static readonly char[] SentenceEnd = { '.', '!', '?', '…' };
    private static readonly char[] FragmentTrim = { ' ', '.', ',', ';', ':' };

    public static string Compose(IReadOnlyList<CastMember>? cast, DirectedScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var members = new Dictionary<string, CastMember>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in cast ?? Array.Empty<CastMember>())
        {
            var name = Normalize(member?.Name);
            if (name.Length > 0)
            {
                members.TryAdd(name, member!);
            }
        }

        // Soggetti presenti: solo nomi del cast, senza duplicati, nell'ordine indicato.
        var present = new List<string>();
        foreach (var raw in scene.Present ?? Array.Empty<string>())
        {
            var name = Normalize(raw);
            if (members.ContainsKey(name) && !present.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                present.Add(name);
            }
        }

        var sentences = new List<string>();
        if (scene.Shot is { IsEmpty: false })
        {
            sentences.Add(Sentence(scene.Shot.Text));
        }

        var subjectSentences = SubjectSentences(members, present, scene.Elements ?? Array.Empty<SceneElement>(), IsOverview(scene.Shot));
        if (subjectSentences.Count > 0)
        {
            sentences.AddRange(subjectSentences);
        }
        else
        {
            sentences.Add(Sentence(scene.Event));
        }

        sentences.Add(Sentence(scene.Setting));

        return string.Join(" ", sentences.Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> ComposeAll(IReadOnlyList<CastMember>? cast, IReadOnlyList<DirectedScene> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        return scenes.Select(s => Compose(cast, s)).ToList();
    }

    private static List<string> SubjectSentences(
        Dictionary<string, CastMember> members, List<string> present, IReadOnlyList<SceneElement> elements, bool overview)
    {
        // Un solo elemento per soggetto (il primo), solo per soggetti presenti.
        var byName = new Dictionary<string, SceneElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in elements)
        {
            var name = Normalize(element?.Subject);
            if (element is not null && present.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                byName.TryAdd(name, element);
            }
        }

        // Nell'ordine di "present" (i soggetti centrali per primi), senza riordinare per profondità. Un soggetto
        // presente senza elemento ha comunque nome e tratti, senza inventare altro.
        // Profondità deterministica: solo il primo soggetto di "present" è in primo piano, e solo se l'inquadratura
        // non è una veduta d'insieme. Gli altri non ricevono nessuna profondità.
        var sentences = new List<string>();
        for (var i = 0; i < present.Count; i++)
        {
            var name = present[i];
            var depth = i == 0 && !overview ? SceneDirectionVocabulary.Foreground : null;
            byName.TryGetValue(name, out var element);
            sentences.Add(ElementSentence(members[name], element, depth));
        }

        return sentences;
    }

    private static bool IsOverview(SceneShot? shot)
        => string.Equals(
            SceneDirectionVocabulary.Match(SceneDirectionVocabulary.Distances, shot?.Distance),
            SceneDirectionVocabulary.Overview, StringComparison.OrdinalIgnoreCase);

    private static string ElementSentence(CastMember member, SceneElement? element, string? depth)
    {
        var text = Fragment(element?.Text);
        var identity = Identity(member);

        if (depth is not null)
        {
            return EndSentence(text.Length > 0 ? $"{identity} {depth}, {text}" : $"{identity} {depth}");
        }

        return EndSentence(text.Length > 0 ? $"{identity}: {text}" : identity);
    }
    // "Nome (tratto, tratto, …)": i tratti del cast, identici in ogni scena.
    private static string Identity(CastMember member)
    {
        var traits = (member.IdentifyingTraits ?? Array.Empty<string>())
            .Select(Fragment)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var name = Normalize(member.Name);
        return traits.Count > 0 ? $"{name} ({string.Join(", ", traits)})" : name;
    }

    // Frase compiuta: spazi normalizzati, iniziale maiuscola, punto finale se manca.
    private static string Sentence(string? value)
    {
        var text = Normalize(value);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        return EndSentence(char.ToUpperInvariant(text[0]) + text[1..]);
    }

    private static string EndSentence(string text)
        => text.Length == 0 || text.IndexOfAny(SentenceEnd, text.Length - 1) >= 0 ? text : text + ".";

    // Frammento da inserire in una frase: spazi normalizzati, senza punteggiatura finale.
    private static string Fragment(string? value) => Normalize(value).TrimEnd(FragmentTrim);

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
