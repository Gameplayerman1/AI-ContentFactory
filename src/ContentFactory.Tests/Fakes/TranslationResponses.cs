using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContentFactory.Tests.Fakes;

/// <summary>Scena di prova della risposta di traduzione (schema v2).</summary>
public sealed record SceneSpec(
    int Order, string Description, string[]? Characters = null, string Colors = "", string Lighting = "");

/// <summary>Risposte JSON di prova per la traduzione strutturata delle descrizioni delle scene (schema v2).</summary>
public static partial class TranslationResponses
{
    public const string Pigeon = "small anthropomorphic pigeon, pearl-grey feathers, lilac chest";

    public static string Json(IEnumerable<SceneSpec> scenes, params (string Name, string Description)[] characters)
        => JsonSerializer.Serialize(new
        {
            characters = characters.Select(c => new { name = c.Name, description = c.Description }),
            scenes = scenes.Select(s => new
            {
                order = s.Order,
                characters = s.Characters ?? Array.Empty<string>(),
                description = s.Description,
                colors = s.Colors,
                lighting = s.Lighting
            })
        });

    /// <summary>Scene senza personaggi, colori né luce.</summary>
    public static string Json(
        IEnumerable<(int Order, string Description)> scenes, params (string Name, string Description)[] characters)
        => Json(scenes.Select(s => new SceneSpec(s.Order, s.Description)), characters);

    /// <summary>Ordini delle scene elencate nel prompt utente ("Scene N: …").</summary>
    public static IReadOnlyList<int> OrdersIn(string userPrompt)
        => SceneLine().Matches(userPrompt).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    /// <summary>
    /// Risponde a qualsiasi richiesta con una scena "English N" per ogni scena elencata nel prompt, il personaggio
    /// "Pino" presente in ognuna (con la stessa descrizione canonica) e nessun colore né luce.
    /// </summary>
    public static string ForPrompt(string userPrompt)
        => Json(
            OrdersIn(userPrompt).Select(o => new SceneSpec(o, $"English {o}", new[] { "Pino" })),
            ("Pino", Pigeon));

    [GeneratedRegex(@"^Scene (\d+):", RegexOptions.Multiline)]
    private static partial Regex SceneLine();
}
