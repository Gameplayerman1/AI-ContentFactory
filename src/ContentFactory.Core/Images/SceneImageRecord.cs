namespace ContentFactory.Core.Images;

/// <summary>
/// Metadati salvati accanto a ogni immagine di scena (<c>scene-{n}.meta.json</c>): cache dei prompt, impronte per
/// riconoscere le immagini obsolete e dati per una futura rigenerazione. Il file descrive uno specifico PNG
/// (<see cref="ImageLength"/> e <see cref="ImageLastWriteUtc"/>).
/// </summary>
/// <param name="EnglishDescription">
/// Descrizione inglese della scena effettivamente usata come soggetto del prompt (assente nei file della
/// pipeline 1, dove il soggetto era la descrizione originale).
/// </param>
public sealed record SceneImageRecord(
    int Version,
    int PipelineVersion,
    string Fingerprint,
    string DescriptionHash,
    string ProfileHash,
    string SettingsHash,
    string PromptHash,
    string PositivePrompt,
    string NegativePrompt,
    string? ProfileName,
    long Seed,
    int Attempt,
    DateTime GeneratedAtUtc,
    long ImageLength,
    DateTime ImageLastWriteUtc,
    string? EnglishDescription = null,
    int? EstimatedTokens = null,
    int? EstimatedSceneTokens = null)
{
    /// <summary>Versione del formato del file: un file di versione diversa non viene considerato valido.</summary>
    public const int CurrentVersion = 1;
}
