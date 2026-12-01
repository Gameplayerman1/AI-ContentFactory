namespace ContentFactory.Core.Ideas;

/// <summary>Idea ancora da salvare (titolo e descrizione come inseriti dall'utente).</summary>
public sealed record IdeaDraft(string? Title, string? Description);

/// <summary>Esito del salvataggio multiplo: le idee create e quante bozze sono state saltate perché già presenti.</summary>
public sealed record CreateManyResult(IReadOnlyList<Idea> Created, int SkippedDuplicates);
