namespace ContentFactory.Core.Formats;

public sealed class GenerationFormatValidationException : Exception
{
    public GenerationFormatValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome del campo non valido (es. "MinScenes"), utile per mapparlo su ModelState.</summary>
    public string Field { get; }

    public static GenerationFormatValidationException DuplicateName()
        => new(nameof(GenerationFormat.Name), "Esiste già un formato con questo nome.");
}