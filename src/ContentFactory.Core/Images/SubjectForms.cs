namespace ContentFactory.Core.Images;

/// <summary>
/// Forme testuali di un soggetto (o gruppo, o oggetto) del catalogo, derivate in modo deterministico dai suoi tratti:
/// la forma completa è <c>ref + tutti i tratti</c>, la breve è <c>ref + i primi <see cref="ShortTraitCount"/> tratti</c>.
/// I tratti sono atomici e ordinati dal più identificativo: la forma breve non può quindi perdere i tratti principali.
/// </summary>
public static class SubjectForms
{
    /// <summary>Numero di tratti mantenuti nella forma breve.</summary>
    public const int ShortTraitCount = 3;

    public static IReadOnlyList<string> TraitsFor(IReadOnlyList<string>? traits, bool useShort)
    {
        var all = traits ?? Array.Empty<string>();
        return useShort ? all.Take(ShortTraitCount).ToList() : all;
    }

    public static string Full(string reference, IReadOnlyList<string>? traits)
        => string.Join(", ", new[] { reference }.Concat(TraitsFor(traits, useShort: false)));

    public static string Short(string reference, IReadOnlyList<string>? traits)
        => string.Join(", ", new[] { reference }.Concat(TraitsFor(traits, useShort: true)));
}
