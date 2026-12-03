using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ContentFactory.Core.Visuals;

namespace ContentFactory.Core.Images;

/// <summary>Impostazioni tecniche che influenzano il risultato di un'immagine.</summary>
/// <param name="StyleSuffix">Suffisso di stile aggiunto al prompt (configurazione).</param>
/// <param name="DefaultNegativePrompt">Negative prompt usato quando il profilo non ne ha uno proprio.</param>
public sealed record ImageGenerationSettings(int Width, int Height, string StyleSuffix, string DefaultNegativePrompt);

/// <summary>Impronte (SHA-256 esadecimale) di una scena, complessiva e per componente.</summary>
/// <param name="Fingerprint">Impronta degli <b>input</b> dell'immagine: cambia se cambia uno dei componenti.</param>
/// <param name="Description">Descrizione della scena.</param>
/// <param name="Profile">Snapshot del profilo visivo (stile, tecnica, palette, illuminazione, negative del profilo).</param>
/// <param name="Settings">Impostazioni tecniche (dimensioni, suffisso, negative predefinito se effettivo).</param>
/// <param name="Prompt">Prompt finale effettivamente inviato. Solo tracciamento: non entra in <paramref name="Fingerprint"/>.</param>
public sealed record SceneImageHashes(
    string Fingerprint, string Description, string Profile, string Settings, string Prompt);

/// <summary>
/// Impronta dell'immagine di una scena, per riconoscere le immagini obsolete. Funzione pura e deterministica,
/// indipendente da cultura e sistema operativo.
/// </summary>
/// <remarks>
/// L'impronta riguarda gli input (descrizione, profilo, impostazioni) e non il testo finale del prompt: quando
/// il soggetto sarà tradotto da un modello AI (non deterministico) lo stato di un'immagine resterà calcolabile
/// senza ritradurre. Il prompt finale è comunque registrato con la sua impronta (<see cref="SceneImageHashes.Prompt"/>).
/// Il nome del profilo, la narrazione e la durata non influenzano l'immagine e quindi non entrano nell'impronta.
/// </remarks>
public static class SceneImageFingerprint
{
    /// <summary>
    /// Da incrementare solo per un cambiamento voluto che renda obsolete tutte le immagini esistenti.
    /// 1 = prompt dalla descrizione originale; 2 = il soggetto del prompt è la descrizione tradotta in inglese;
    /// 3 = prompt composto dai campi strutturati della scena (personaggi canonici, azioni e ambiente, colori, luce)
    /// con Palette e Lighting del profilo usate solo come predefiniti;
    /// 4 = schema di traduzione v3: soggetti generici con descrizione completa/breve e azione, composizione,
    /// esclusioni nel negative prompt;
    /// 5 = schema di traduzione v4: soggetti con ID e tratti ordinati, gruppi, oggetti, interazioni, luce ed
    /// esclusioni con evidenza letterale.
    /// </summary>
    public const int PipelineVersion = 5;

    public static SceneImageHashes Compute(
        string description, VisualSnapshot? visual, ImageGenerationSettings settings, ImagePrompt finalPrompt)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(finalPrompt);

        var descriptionHash = Hash("description", Normalize(description));

        var profileHash = visual is null
            ? Hash("profile", "none")
            : Hash(
                "profile",
                Normalize(visual.Style),
                Normalize(visual.Technique),
                Normalize(visual.Palette),
                Normalize(visual.Lighting),
                Normalize(visual.NegativePrompt));

        // Il negative predefinito conta solo se è quello effettivamente usato (il profilo non ne ha uno).
        var defaultNegativeIsEffective = string.IsNullOrWhiteSpace(visual?.NegativePrompt);

        var settingsHash = Hash(
            "settings",
            settings.Width.ToString(CultureInfo.InvariantCulture),
            settings.Height.ToString(CultureInfo.InvariantCulture),
            Normalize(settings.StyleSuffix),
            defaultNegativeIsEffective ? Normalize(settings.DefaultNegativePrompt) : string.Empty);

        var fingerprint = Hash(
            "scene-image",
            PipelineVersion.ToString(CultureInfo.InvariantCulture),
            descriptionHash,
            profileHash,
            settingsHash);

        var promptHash = Hash("prompt", Normalize(finalPrompt.Positive), Normalize(finalPrompt.Negative));

        return new SceneImageHashes(fingerprint, descriptionHash, profileHash, settingsHash, promptHash);
    }

    /// <summary>Spazi esterni e tipo di a capo non devono rendere obsoleta un'immagine.</summary>
    public static string Normalize(string? value)
        => (value ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    // Ogni parte è preceduta dalla propria lunghezza: ("ab","c") e ("a","bc") danno impronte diverse.
    internal static string Hash(params string[] parts)
    {
        var canonical = new StringBuilder();
        foreach (var part in parts)
        {
            canonical.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }
}
