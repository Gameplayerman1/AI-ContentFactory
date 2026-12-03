namespace ContentFactory.Core.Ai;

/// <summary>
/// Parametri di generazione specifici di una singola richiesta. Un valore nullo significa "default del provider":
/// senza opzioni la richiesta è identica a quella di prima.
/// </summary>
/// <param name="NumCtx">Dimensione della finestra di contesto, in token.</param>
/// <param name="Temperature">Temperatura di campionamento.</param>
/// <param name="Seed">Seme del campionamento (solo se serve un risultato riproducibile).</param>
public sealed record TextGenerationOptions(int? NumCtx = null, double? Temperature = null, int? Seed = null);
