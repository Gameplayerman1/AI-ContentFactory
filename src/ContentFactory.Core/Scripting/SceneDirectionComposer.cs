using System.Text.RegularExpressions;

namespace ContentFactory.Core.Scripting;

/// <summary>Soggetto ricorrente dello script (cast): identità visiva stabile, uguale in tutte le scene.</summary>
/// <param name="Name">Nome con cui il soggetto è chiamato nello script.</param>
/// <param name="IdentifyingTraits">
/// Da 2 a 4 tratti visivi distintivi e stabili (il primo dice che cosa è il soggetto). Sono l'unica descrizione fisica
/// del soggetto: il codice li riutilizza identici in ogni scena in cui compare.
/// </param>
public sealed record CastMember(string Name, IReadOnlyList<string> IdentifyingTraits);

/// <summary>Regia visiva di una scena, nella forma prodotta dal modello.</summary>
/// <param name="Event">Evento concreto che la scena rappresenta.</param>
/// <param name="Shot">Inquadratura scelta in funzione dell'evento.</param>
/// <param name="Composition">Posizioni, pose, azioni e interazioni, in forma di descrizione naturale.</param>
/// <param name="Setting">Ambiente e disposizione degli elementi.</param>
public sealed record DirectedScene(string Event, string Shot, string Composition, string Setting)
{
    /// <summary>True se la regia non contiene nulla da comporre.</summary>
    public bool IsEmpty
        => string.IsNullOrWhiteSpace(Event)
           && string.IsNullOrWhiteSpace(Shot)
           && string.IsNullOrWhiteSpace(Composition)
           && string.IsNullOrWhiteSpace(Setting);
}

/// <summary>
/// Trasforma la regia di una scena in una <c>VisualDescription</c> continua. Funzione pura e deterministica,
/// indipendente dalla lingua (usa solo punteggiatura: tutte le parole vengono dal modello) e da qualsiasi nicchia.
/// Non tronca e non riassume mai: il controllo del limite di lunghezza spetta a chi la usa.
/// </summary>
/// <remarks>
/// Ordine: inquadratura, evento, composizione, ambiente. I tratti del cast vengono aggiunti, identici, tra parentesi
/// subito dopo la prima menzione del nome del soggetto in ciascuna scena. I nomi che non compaiono nel testo non
/// aggiungono nulla, e le parole che non corrispondono a nessun nome del cast restano come scritte dal modello:
/// non vengono mai inventate caratteristiche.
/// </remarks>
public static class SceneDirectionComposer
{
    private static readonly char[] SentenceEnd = { '.', '!', '?', '…' };
    private static readonly char[] FragmentTrim = { ' ', '.', ',', ';', ':' };

    public static IReadOnlyList<string> ComposeAll(IReadOnlyList<CastMember>? cast, IReadOnlyList<DirectedScene> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        return scenes.Select(s => Compose(cast, s)).ToList();
    }

    public static string Compose(IReadOnlyList<CastMember>? cast, DirectedScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var text = string.Join(" ", new[] { scene.Shot, scene.Event, scene.Composition, scene.Setting }
            .Select(Sentence)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));

        return AttachIdentities(text, cast);
    }

    // Dopo la prima menzione di ogni soggetto del cast: " (tratto, tratto, …)". Un solo passaggio sul testo, così i
    // tratti inseriti non vengono scambiati per nuove menzioni.
    private static string AttachIdentities(string text, IReadOnlyList<CastMember>? cast)
    {
        if (text.Length == 0 || cast is null)
        {
            return text;
        }

        var identities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in cast)
        {
            var name = Normalize(member?.Name);
            var traits = (member?.IdentifyingTraits ?? Array.Empty<string>())
                .Select(Fragment)
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (name.Length > 0 && traits.Count > 0)
            {
                identities.TryAdd(name, string.Join(", ", traits));
            }
        }

        if (identities.Count == 0)
        {
            return text;
        }

        // Nomi più lunghi per primi: "Luna Rossa" prevale su "Luna".
        var alternatives = string.Join("|", identities.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape));
        var pattern = new Regex(
            $@"(?<![\p{{L}}\p{{N}}_])(?:{alternatives})(?![\p{{L}}\p{{N}}_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var attached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return pattern.Replace(text, match =>
            identities.TryGetValue(match.Value, out var traits) && attached.Add(match.Value)
                ? $"{match.Value} ({traits})"
                : match.Value);
    }

    // Frase compiuta: spazi normalizzati, iniziale maiuscola, punto finale se manca.
    private static string Sentence(string? value)
    {
        var text = Normalize(value);
        if (text.Length == 0)
        {
            return string.Empty;
        }

        text = char.ToUpperInvariant(text[0]) + text[1..];
        return text.IndexOfAny(SentenceEnd, text.Length - 1) >= 0 ? text : text + ".";
    }

    // Frammento da inserire in una frase: spazi normalizzati, senza punteggiatura finale.
    private static string Fragment(string? value) => Normalize(value).TrimEnd(FragmentTrim);

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
