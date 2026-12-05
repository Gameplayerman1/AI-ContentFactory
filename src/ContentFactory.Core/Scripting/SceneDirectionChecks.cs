using System.Text.RegularExpressions;

namespace ContentFactory.Core.Scripting;

/// <summary>
/// Vocabolario chiuso della regia di scena: i valori che il modello può scegliere per inquadratura (distanza,
/// angolazione, orientamento). Nessuna combinazione è vietata.
/// Valori generici, indipendenti da nicchia, pubblico e piattaforma.
/// </summary>
public static class SceneDirectionVocabulary
{
    public static readonly IReadOnlyList<string> Distances = new[]
    {
        "dettaglio", "primo piano", "piano medio", "campo lungo", Overview
    };

    public static readonly IReadOnlyList<string> Angles = new[]
    {
        "livello degli occhi", "dal basso", "dall'alto", "zenitale"
    };

    public static readonly IReadOnlyList<string> Orientations = new[] { "frontale", "laterale", "alle spalle" };

    /// <summary>Distanza che indica una veduta d'insieme: in questa inquadratura nessun soggetto riceve una profondità.</summary>
    public const string Overview = "veduta d'insieme";

    /// <summary>Profondità assegnata dal composer al primo soggetto presente (mai scelta dal modello).</summary>
    public const string Foreground = "in primo piano";

    /// <summary>
    /// Restituisce il valore ammesso corrispondente (senza distinguere maiuscole, spazi in eccesso o tipo di
    /// apostrofo), oppure null se <paramref name="value"/> non è nell'insieme.
    /// </summary>
    public static string? Match(IReadOnlyList<string> allowed, string? value)
    {
        var key = Normalize(value);
        if (key.Length == 0)
        {
            return null;
        }

        return allowed.FirstOrDefault(a => string.Equals(a, key, StringComparison.OrdinalIgnoreCase));
    }

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty).Replace('’', '\'').Replace('`', '\'')
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// Controlli deterministici e conservativi sulla regia di una scena. Funzioni pure e generiche. Esistono solo due
/// anomalie per cui vale la pena una richiesta di correzione (con un tetto per script); tutto il resto viene corretto
/// dal codice senza chiamate o ignorato.
/// </summary>
public static class SceneDirectionChecks
{
    /// <summary>Numero massimo di richieste di correzione in tutto uno script (al massimo una per scena).</summary>
    public const int MaxCorrectionsPerScript = 2;

    /// <summary>
    /// Di queste, al massimo una può essere dovuta alla ripetizione dell'inquadratura: così la ripetizione non può mai
    /// consumare tutto il budget e almeno una correzione resta sempre disponibile per i nomi non presenti.
    /// </summary>
    public const int MaxRepeatedShotCorrectionsPerScript = 1;

    /// <summary>Con questo numero di scene consecutive con la stessa inquadratura si interviene (due uguali no).</summary>
    public const int RepeatedShotLimit = 3;

    /// <summary>
    /// Nomi del cast non presenti nella scena che il testo libero degli elementi cita comunque (parola intera,
    /// senza distinguere maiuscole). Ordine del cast, senza duplicati. Un nome che compare già nei testi della scena
    /// (<paramref name="sceneTexts"/>: narrazione, evento, luogo) non viene segnalato: lì è una parola dell'ambiente o
    /// dell'azione, non un personaggio assente. Stesso confronto a confini di parola, nessuna regola linguistica.
    /// </summary>
    public static IReadOnlyList<string> AbsentCastMentions(
        IReadOnlyList<CastMember>? cast, IEnumerable<string> presentNames, IEnumerable<string?> texts,
        IEnumerable<string?>? sceneTexts = null)
    {
        ArgumentNullException.ThrowIfNull(presentNames);
        ArgumentNullException.ThrowIfNull(texts);

        if (cast is null || cast.Count == 0)
        {
            return Array.Empty<string>();
        }

        var present = new HashSet<string>(
            presentNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
            StringComparer.OrdinalIgnoreCase);
        var body = string.Join(" ", texts.Where(t => !string.IsNullOrWhiteSpace(t)));
        if (body.Length == 0)
        {
            return Array.Empty<string>();
        }

        var context = string.Join(" ", (sceneTexts ?? Array.Empty<string?>()).Where(t => !string.IsNullOrWhiteSpace(t)));
        var result = new List<string>();
        foreach (var member in cast)
        {
            var name = member?.Name?.Trim();
            if (string.IsNullOrEmpty(name) || present.Contains(name) ||
                result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var pattern = $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}_])";
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            if (Regex.IsMatch(body, pattern, options) && !Regex.IsMatch(context, pattern, options))
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>
    /// True se l'inquadratura corrente, già uguale alle ultime <c>RepeatedShotLimit - 1</c> scene, sarebbe la
    /// terza consecutiva identica. Le inquadrature incomplete (chiave nulla) non contano mai.
    /// </summary>
    public static bool RepeatsShot(IReadOnlyList<string?> previousKeys, string? currentKey)
    {
        ArgumentNullException.ThrowIfNull(previousKeys);

        var needed = RepeatedShotLimit - 1;
        if (currentKey is null || previousKeys.Count < needed)
        {
            return false;
        }

        return previousKeys.Skip(previousKeys.Count - needed).All(k => string.Equals(k, currentKey, StringComparison.Ordinal));
    }
}
