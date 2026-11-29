namespace ContentFactory.Core.Visuals;

public sealed class VisualProfileValidationException : Exception
{
    public VisualProfileValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome del campo non valido (es. "Name"), utile per mapparlo su ModelState.</summary>
    public string Field { get; }

    public static VisualProfileValidationException DuplicateName()
        => new(nameof(VisualProfile.Name), "Esiste già un profilo visivo con questo nome.");
}