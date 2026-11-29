namespace ContentFactory.Core.Visuals;

/// <summary>Copia immutabile delle impostazioni di un profilo visivo, indipendente da modifiche successive al profilo.</summary>
public sealed record VisualSnapshot(
    string ProfileName,
    string Style,
    string Technique,
    string Palette,
    string Lighting,
    string NegativePrompt)
{
    public static VisualSnapshot From(VisualProfile profile)
        => new(
            profile.Name,
            profile.Style,
            profile.Technique,
            profile.Palette,
            profile.Lighting,
            profile.NegativePrompt);
}