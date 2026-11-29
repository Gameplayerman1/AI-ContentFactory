namespace ContentFactory.Core.Scripting;

/// <summary>Dati di una scena in ingresso al service. I valori null sono trattati come vuoti dalla validazione.</summary>
public sealed record SceneInput(string Narration, string VisualDescription, int EstimatedDurationSeconds);