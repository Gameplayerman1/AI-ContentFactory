using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContentFactory.Tests.Fakes;

/// <summary>Soggetto di prova del catalogo della risposta di traduzione (schema v4).</summary>
public sealed record SubjectSpec(string Id, string Name, string Ref, params string[] Traits);

/// <summary>Soggetto di prova presente in una scena.</summary>
public sealed record SceneSubjectSpec(string Id, string Action = "", string Position = "");

public sealed record GroupSpec(
    string Id, string Ref, string Count = "", string[]? Traits = null, string Position = "", string Action = "");

public sealed record ObjectSpec(string Id, string Ref, string[]? Traits = null, string Position = "");

public sealed record InteractionSpec(string Actor, string[] Targets, string Text);

public sealed record EvidenceSpec(string Value, string Evidence);

public sealed record AvoidSpec(string Term, string Evidence);

/// <summary>Scena di prova della risposta di traduzione (schema v4).</summary>
public sealed record SceneSpec(
    int Order,
    string Environment = "",
    SceneSubjectSpec[]? Subjects = null,
    string Framing = "",
    GroupSpec[]? Groups = null,
    ObjectSpec[]? Objects = null,
    InteractionSpec[]? Interactions = null,
    EvidenceSpec? Palette = null,
    EvidenceSpec? Lighting = null,
    AvoidSpec[]? Avoid = null);

/// <summary>Risposte JSON di prova per la traduzione strutturata delle descrizioni delle scene (schema v4).</summary>
public static partial class TranslationResponses
{
    // Soggetti di prova (il caso di regressione "Pino e Briciola"; altri contenuti sono nei test di nicchie diverse).
    public static readonly SubjectSpec Pino = new(
        "s1", "Pino", "pigeon", "peach beak", "pearl-grey feathers", "lilac chest", "amber eyes");

    public static readonly SubjectSpec Briciola = new(
        "s2", "Briciola", "rabbit", "long upright ears", "cream fluffy coat", "blue bow near one ear", "brown eyes");

    /// <summary>Forma completa attesa nel prompt: categoria e tutti i tratti.</summary>
    public static string Full(SubjectSpec subject) => string.Join(", ", new[] { subject.Ref }.Concat(subject.Traits));

    /// <summary>Forma breve attesa nel prompt: categoria e i primi tre tratti.</summary>
    public static string Short(SubjectSpec subject) => string.Join(", ", new[] { subject.Ref }.Concat(subject.Traits.Take(3)));

    public static string Json(IEnumerable<SceneSpec> scenes, params SubjectSpec[] subjects)
        => JsonSerializer.Serialize(new
        {
            subjects = subjects.Select(s => new { id = s.Id, name = s.Name, @ref = s.Ref, traits = s.Traits }),
            scenes = scenes.Select(s => new
            {
                order = s.Order,
                framing = s.Framing,
                subjects = (s.Subjects ?? Array.Empty<SceneSubjectSpec>())
                    .Select(x => new { id = x.Id, position = x.Position, action = x.Action }),
                groups = (s.Groups ?? Array.Empty<GroupSpec>())
                    .Select(g => new { id = g.Id, @ref = g.Ref, count = g.Count, traits = g.Traits ?? Array.Empty<string>(), position = g.Position, action = g.Action }),
                objects = (s.Objects ?? Array.Empty<ObjectSpec>())
                    .Select(o => new { id = o.Id, @ref = o.Ref, traits = o.Traits ?? Array.Empty<string>(), position = o.Position }),
                interactions = (s.Interactions ?? Array.Empty<InteractionSpec>())
                    .Select(i => new { actor = i.Actor, targets = i.Targets, text = i.Text }),
                environment = s.Environment,
                palette = new { value = s.Palette?.Value ?? "", evidence = s.Palette?.Evidence ?? "" },
                lighting = new { value = s.Lighting?.Value ?? "", evidence = s.Lighting?.Evidence ?? "" },
                avoid = (s.Avoid ?? Array.Empty<AvoidSpec>()).Select(a => new { term = a.Term, evidence = a.Evidence })
            })
        });

    /// <summary>Scene con la sola ambientazione.</summary>
    public static string Json(IEnumerable<(int Order, string Environment)> scenes, params SubjectSpec[] subjects)
        => Json(scenes.Select(s => new SceneSpec(s.Order, s.Environment)), subjects);

    /// <summary>Ordini delle scene elencate nel prompt utente ("Scene N: …").</summary>
    public static IReadOnlyList<int> OrdersIn(string userPrompt)
        => SceneLine().Matches(userPrompt).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    /// <summary>
    /// Risponde a qualsiasi richiesta con una scena per ogni scena elencata nel prompt: ambiente "English N", il
    /// soggetto "Pino" (s1) con azione "action N", nessuna luce, nessun colore, nessuna esclusione.
    /// </summary>
    public static string ForPrompt(string userPrompt)
        => Json(
            OrdersIn(userPrompt).Select(o => new SceneSpec(o, $"English {o}", new[] { new SceneSubjectSpec("s1", $"action {o}") })),
            Pino);

    [GeneratedRegex(@"^Scene (\d+):", RegexOptions.Multiline)]
    private static partial Regex SceneLine();
}
