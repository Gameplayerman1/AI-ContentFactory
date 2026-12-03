using System.Text.RegularExpressions;

namespace ContentFactory.Core.Images;

// Forma "grezza" della risposta del modello (tutto facoltativo: la validazione decide cosa è accettabile).
internal sealed record GeneratedTranslation(List<GeneratedSubject?>? Subjects, List<GeneratedScene?>? Scenes);

internal sealed record GeneratedSubject(string? Id, string? Name, string? Ref, List<string?>? Traits);

internal sealed record GeneratedSceneSubject(string? Id, string? Position, string? Action);

internal sealed record GeneratedGroup(
    string? Id, string? Ref, string? Count, List<string?>? Traits, string? Position, string? Action);

internal sealed record GeneratedObject(string? Id, string? Ref, List<string?>? Traits, string? Position);

internal sealed record GeneratedInteraction(string? Actor, List<string?>? Targets, string? Text);

internal sealed record GeneratedEvidence(string? Value, string? Evidence);

internal sealed record GeneratedAvoid(string? Term, string? Evidence);

internal sealed record GeneratedScene(
    int Order,
    string? Framing,
    List<GeneratedSceneSubject?>? Subjects,
    List<GeneratedGroup?>? Groups,
    List<GeneratedObject?>? Objects,
    List<GeneratedInteraction?>? Interactions,
    string? Environment,
    GeneratedEvidence? Palette,
    GeneratedEvidence? Lighting,
    List<GeneratedAvoid?>? Avoid);

/// <summary>
/// Validazione deterministica della traduzione v4. Raccoglie <b>tutti</b> gli errori (messaggi in inglese, specifici,
/// pensati per essere restituiti al modello nel nuovo tentativo) invece di fermarsi al primo. Le regole sono
/// strutturali (ID, riferimenti, segnaposto, unicità) e poche regole lessicali circoscritte; luce, schema di colori
/// ed esclusioni non validi per mancanza di evidenza vengono semplicemente scartati. Nessuna regola di nicchia.
/// </summary>
internal static class SceneTranslationValidator
{
    private const int MaxRefWords = 3;
    private const int MinSharedPhraseLetters = 13;

    private static readonly Regex IdPattern = new(@"^[A-Za-z][A-Za-z0-9_]{1,15}$", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"\{([^{}]*)\}", RegexOptions.Compiled);
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

    public static (SceneDescriptionTranslation? Result, IReadOnlyList<string> Issues) Validate(
        GeneratedTranslation generated, IReadOnlyList<SceneDescriptionInput> expected)
    {
        var issues = new List<string>();

        var catalog = BuildCatalog(generated.Subjects, issues);
        var names = catalog
            .Select(s => s.Name)
            .Where(n => n.Length >= 2 && char.IsUpper(n[0])
                        && !catalog.Any(c => string.Equals(c.Ref, n, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var byOrder = new Dictionary<int, GeneratedScene>();
        foreach (var scene in generated.Scenes ?? new List<GeneratedScene?>())
        {
            if (scene is null)
            {
                issues.Add("a scene entry is empty");
            }
            else if (!byOrder.TryAdd(scene.Order, scene))
            {
                issues.Add($"scene {scene.Order} appears more than once");
            }
        }

        var scenes = new List<TranslatedScene>(expected.Count);
        foreach (var input in expected)
        {
            if (!byOrder.TryGetValue(input.Order, out var scene))
            {
                issues.Add($"scene {input.Order} is missing");
                continue;
            }

            var built = BuildScene(input, scene, catalog, names, issues);
            if (built is not null)
            {
                scenes.Add(built);
            }
        }

        if (byOrder.Keys.Any(o => expected.All(e => e.Order != o)))
        {
            issues.Add("the answer contains scenes that were not requested");
        }

        return issues.Count > 0 ? (null, issues) : (new SceneDescriptionTranslation(catalog, scenes), issues);
    }

    // ---- Catalogo ----

    private static List<SubjectDescription> BuildCatalog(List<GeneratedSubject?>? generated, List<string> issues)
    {
        var catalog = new List<SubjectDescription>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var list = generated ?? new List<GeneratedSubject?>();
        for (var i = 0; i < list.Count; i++)
        {
            var subject = list[i];
            if (subject is null)
            {
                issues.Add($"subjects[{i}] is empty");
                continue;
            }

            var id = Trim(subject.Id);
            var label = id.Length > 0 ? $"subject \"{id}\"" : $"subject #{i + 1}";
            var valid = true;

            if (id.Length == 0)
            {
                issues.Add($"{label} has no id");
                valid = false;
            }
            else if (!IdPattern.IsMatch(id))
            {
                issues.Add($"{label}: the id must be 2 to 16 letters or digits starting with a letter");
                valid = false;
            }
            else if (!ids.Add(id))
            {
                issues.Add($"{label}: the id is used by more than one subject");
                valid = false;
            }

            var name = Trim(subject.Name);
            if (name.Length == 0)
            {
                issues.Add($"{label} has no name");
                valid = false;
            }
            else if (!names.Add(name))
            {
                issues.Add($"{label}: the name \"{name}\" is defined more than once");
                valid = false;
            }

            var reference = Trim(subject.Ref);
            if (reference.Length == 0)
            {
                issues.Add($"{label} has no ref");
                valid = false;
            }
            else if (WordCount(reference) > MaxRefWords)
            {
                issues.Add($"{label}: the ref \"{reference}\" must be a short noun phrase of at most {MaxRefWords} words; move features to traits");
                valid = false;
            }
            else if (!refs.Add(reference))
            {
                issues.Add($"{label}: the ref \"{reference}\" is already used by another subject; make every ref unique");
                valid = false;
            }

            var traits = Atomize(subject.Traits);
            if (traits.Count == 0)
            {
                issues.Add($"{label} has no traits");
                valid = false;
            }

            if (valid)
            {
                catalog.Add(new SubjectDescription(id, name, reference, traits));
            }
        }

        return catalog;
    }

    // ---- Scene ----

    private sealed class Entity
    {
        public required string Id { get; init; }

        public required string Ref { get; init; }
    }

    private static TranslatedScene? BuildScene(
        SceneDescriptionInput input, GeneratedScene scene, IReadOnlyList<SubjectDescription> catalog,
        IReadOnlyList<string> names, List<string> issues)
    {
        var order = input.Order;
        var prefix = $"scene {order}";
        var startIssues = issues.Count;

        var entities = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);
        var knownIds = new HashSet<string>(catalog.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        var presentRefs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // ref -> id

        // Soggetti del catalogo presenti.
        var subjects = new List<(SceneSubjectEntry Entry, string Raw)>();
        foreach (var item in scene.Subjects ?? new List<GeneratedSceneSubject?>())
        {
            var id = Trim(item?.Id);
            if (id.Length == 0)
            {
                continue;
            }

            var match = catalog.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                issues.Add($"{prefix}: the subject id \"{id}\" is not in the catalog");
                continue;
            }

            if (entities.ContainsKey(match.Id))
            {
                continue; // stesso soggetto ripetuto: vale la prima occorrenza
            }

            entities[match.Id] = new Entity { Id = match.Id, Ref = match.Ref };
            presentRefs[match.Ref] = match.Id;
            subjects.Add((new SceneSubjectEntry(match.Id, Trim(item!.Position), Trim(item.Action)), item.Action ?? string.Empty));
        }

        // Gruppi e oggetti locali alla scena.
        var groups = new List<SceneGroup>();
        foreach (var item in scene.Groups ?? new List<GeneratedGroup?>())
        {
            if (item is null)
            {
                continue;
            }

            var id = RegisterLocal(item.Id, item.Ref, "group", prefix, knownIds, entities, presentRefs, issues);
            if (id is not null)
            {
                groups.Add(new SceneGroup(
                    id, Trim(item.Ref), Trim(item.Count), Atomize(item.Traits), Trim(item.Position), Trim(item.Action)));
            }
        }

        var objects = new List<SceneObject>();
        foreach (var item in scene.Objects ?? new List<GeneratedObject?>())
        {
            if (item is null)
            {
                continue;
            }

            var id = RegisterLocal(item.Id, item.Ref, "object", prefix, knownIds, entities, presentRefs, issues);
            if (id is not null)
            {
                objects.Add(new SceneObject(id, Trim(item.Ref), Atomize(item.Traits), Trim(item.Position)));
            }
        }

        var environment = Trim(scene.Environment);
        var framing = Trim(scene.Framing);

        // Termini che le azioni e le relazioni non devono ripetere: nomi propri, id e ref.
        var forbiddenIds = knownIds.Concat(entities.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var forbiddenRefs = catalog.Select(c => c.Ref).Concat(entities.Values.Select(e => e.Ref))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var (entry, raw) in subjects)
        {
            CheckOwnText(raw, $"{prefix}, subject \"{entry.Id}\" action", environment, names, forbiddenIds, forbiddenRefs, issues, isAction: true);
        }

        foreach (var group in groups)
        {
            CheckOwnText(group.Action, $"{prefix}, group \"{group.Id}\" action", environment, names, forbiddenIds, forbiddenRefs, issues, isAction: true);
        }

        foreach (var text in new[] { (framing, "framing"), (environment, "environment") })
        {
            CheckNames(text.Item1, $"{prefix} {text.Item2}", names, issues);
        }

        foreach (var trait in groups.SelectMany(g => g.Traits).Concat(objects.SelectMany(o => o.Traits)))
        {
            CheckNames(trait, $"{prefix} trait", names, issues);
        }

        var interactions = BuildInteractions(
            scene.Interactions, entities, prefix, environment, names, forbiddenIds, forbiddenRefs, issues);

        if (subjects.Count == 0 && groups.Count == 0 && objects.Count == 0 && environment.Length == 0)
        {
            issues.Add($"{prefix} has no subjects, groups, objects or environment");
        }

        var source = input.Description ?? string.Empty;
        var avoid = (scene.Avoid ?? new List<GeneratedAvoid?>())
            .Where(a => a is not null && IsGrounded(a.Evidence, source) && Trim(a.Term).Length > 0)
            .Select(a => Trim(a!.Term))
            .Where(term => !presentRefs.ContainsKey(term))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(SceneDescriptionTranslationPrompt.MaxAvoidTerms)
            .ToList();

        return issues.Count > startIssues
            ? null
            : new TranslatedScene(
                order, framing,
                subjects.Select(s => s.Entry).ToList(), groups, objects, interactions, environment,
                Grounded(scene.Palette, source), Grounded(scene.Lighting, source), avoid);
    }

    // Registra un gruppo o un oggetto della scena: id valido, non già usato, ref univoco tra gli elementi presenti.
    private static string? RegisterLocal(
        string? rawId, string? rawRef, string kind, string prefix, HashSet<string> knownIds,
        Dictionary<string, Entity> entities, Dictionary<string, string> presentRefs, List<string> issues)
    {
        var id = Trim(rawId);
        var reference = Trim(rawRef);
        var label = id.Length > 0 ? $"{prefix}, {kind} \"{id}\"" : $"{prefix}, a {kind}";
        var valid = true;

        if (id.Length == 0 || !IdPattern.IsMatch(id))
        {
            issues.Add($"{label} needs an id of 2 to 16 letters or digits starting with a letter");
            return null;
        }

        if (!knownIds.Add(id))
        {
            issues.Add($"{label}: the id is already used by a subject or another element of the scene");
            valid = false;
        }

        if (reference.Length == 0)
        {
            issues.Add($"{label} has no ref");
            valid = false;
        }
        else if (WordCount(reference) > MaxRefWords)
        {
            issues.Add($"{label}: the ref \"{reference}\" must be a short noun phrase of at most {MaxRefWords} words");
            valid = false;
        }
        else if (presentRefs.TryGetValue(reference, out var other))
        {
            issues.Add($"{label}: the ref \"{reference}\" is already used by \"{other}\" in this scene; make every ref unique");
            valid = false;
        }

        if (!valid)
        {
            return null;
        }

        entities[id] = new Entity { Id = id, Ref = reference };
        presentRefs[reference] = id;
        return id;
    }

    private static List<SceneInteraction> BuildInteractions(
        List<GeneratedInteraction?>? generated, Dictionary<string, Entity> entities, string prefix, string environment,
        IReadOnlyList<string> names, IReadOnlyList<string> forbiddenIds, IReadOnlyList<string> forbiddenRefs,
        List<string> issues)
    {
        var result = new List<SceneInteraction>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in generated ?? new List<GeneratedInteraction?>())
        {
            if (item is null)
            {
                continue;
            }

            var label = $"{prefix}, interaction \"{Trim(item.Text)}\"";
            var startIssues = issues.Count;

            var actorKey = Trim(item.Actor);
            if (!entities.TryGetValue(actorKey, out var actor))
            {
                issues.Add($"{label}: the actor \"{actorKey}\" is not an element of this scene");
                continue;
            }

            var targets = new List<string>();
            foreach (var raw in item.Targets ?? new List<string?>())
            {
                var key = Trim(raw);
                if (!entities.TryGetValue(key, out var target))
                {
                    issues.Add($"{label}: the target \"{key}\" is not an element of this scene");
                }
                else if (string.Equals(target.Id, actor.Id, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{label}: an element cannot act on itself");
                }
                else if (!targets.Contains(target.Id, StringComparer.OrdinalIgnoreCase))
                {
                    targets.Add(target.Id);
                }
            }

            if (targets.Count == 0 && issues.Count == startIssues)
            {
                issues.Add($"{label}: an interaction needs at least one target; a movement of a single element is an action");
            }

            var text = Trim(item.Text);
            var used = new List<string>();
            var canonical = Placeholder.Replace(text, m =>
            {
                var key = m.Groups[1].Value.Trim();
                if (entities.TryGetValue(key, out var e))
                {
                    used.Add(e.Id);
                    return "{" + e.Id + "}";
                }

                issues.Add($"{label}: the placeholder {m.Value} is not an element of this scene");
                return m.Value;
            });

            var expectedIds = new[] { actor.Id }.Concat(targets).ToList();
            if (issues.Count == startIssues
                && (used.Count != expectedIds.Count
                    || !expectedIds.All(id => used.Contains(id, StringComparer.OrdinalIgnoreCase))))
            {
                issues.Add($"{label}: the text must contain exactly one placeholder for the actor and for each target, written like {{id}}");
            }

            var remainder = Placeholder.Replace(text, " ");
            CheckOwnText(remainder, label, environment, names, forbiddenIds, forbiddenRefs, issues, isAction: false);

            if (issues.Count > startIssues)
            {
                continue;
            }

            var key2 = $"{actor.Id}|{string.Join(",", targets.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))}|{canonical}";
            if (seen.Add(key2))
            {
                result.Add(new SceneInteraction(actor.Id, targets, canonical));
            }
        }

        return result;
    }

    // ---- Controlli lessicali circoscritti ----

    // Un'azione o il testo di una relazione non ripete nomi propri, id, ref né l'ambiente; per il resto è libero.
    private static void CheckOwnText(
        string? text, string label, string environment, IReadOnlyList<string> names,
        IReadOnlyList<string> ids, IReadOnlyList<string> refs, List<string> issues, bool isAction)
    {
        var value = text ?? string.Empty;
        if (value.Trim().Length == 0)
        {
            return;
        }

        if (isAction && Placeholder.IsMatch(value))
        {
            issues.Add($"{label} must not contain placeholders in braces; relations with other elements belong to \"interactions\"");
        }

        CheckNames(value, label, names, issues);

        foreach (var id in ids)
        {
            if (ContainsWord(value, id, ignoreCase: true))
            {
                issues.Add($"{label} mentions the id \"{id}\"");
            }
        }

        foreach (var reference in refs)
        {
            if (ContainsWord(value, reference, ignoreCase: true))
            {
                issues.Add($"{label} repeats \"{reference}\": refer to other elements only through \"interactions\" and never repeat the category of the subject");
            }
        }

        if (environment.Length > 0 && SharesLongPhrase(value, environment))
        {
            issues.Add($"{label} repeats part of the environment; the setting belongs to \"environment\" only");
        }
    }

    private static void CheckNames(string? text, string label, IReadOnlyList<string> names, List<string> issues)
    {
        foreach (var name in names)
        {
            if (ContainsWord(text ?? string.Empty, name, ignoreCase: false))
            {
                issues.Add($"{label} uses the proper name \"{name}\"; proper names are only allowed in \"name\" fields");
            }
        }
    }

    private static bool ContainsWord(string text, string word, bool ignoreCase)
        => word.Length > 0 && Regex.IsMatch(
            text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])",
            ignoreCase ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant);

    // Tre parole consecutive in comune (con abbastanza lettere da non essere una locuzione banale).
    private static bool SharesLongPhrase(string a, string b)
    {
        var first = Words(a);
        var second = Words(b);
        if (first.Count < 3 || second.Count < 3)
        {
            return false;
        }

        var phrases = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + 2 < second.Count; i++)
        {
            phrases.Add($"{second[i]} {second[i + 1]} {second[i + 2]}");
        }

        for (var i = 0; i + 2 < first.Count; i++)
        {
            var phrase = $"{first[i]} {first[i + 1]} {first[i + 2]}";
            if (phrases.Contains(phrase) && phrase.Count(char.IsLetterOrDigit) >= MinSharedPhraseLetters)
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> Words(string text)
        => Word.Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    // ---- Evidenze ----

    private static string Grounded(GeneratedEvidence? field, string source)
        => field is not null && Trim(field.Value).Length > 0 && IsGrounded(field.Evidence, source)
            ? Trim(field.Value)
            : string.Empty;

    // L'evidenza deve essere una citazione letterale (senza distinzione di maiuscole né di spazi) della descrizione originale.
    internal static bool IsGrounded(string? evidence, string source)
    {
        var quote = Normalize(evidence);
        return quote.Length >= 2 && Normalize(source).Contains(quote, StringComparison.Ordinal);
    }

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty).Trim().Trim('"', '\'', '“', '”', '«', '»')
            .ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ---- Utilità ----

    private static string Trim(string? value) => value?.Trim() ?? string.Empty;

    private static int WordCount(string value) => Word.Matches(value).Count;

    // Tratti atomici: separatori di elenco interni dividono il tratto; vuoti e doppioni scartati, ordine mantenuto.
    internal static List<string> Atomize(IEnumerable<string?>? traits)
        => (traits ?? Array.Empty<string?>())
            .SelectMany(t => (t ?? string.Empty).Split(new[] { ',', ';' }))
            .Select(t => t.Trim().TrimEnd('.', ' '))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
