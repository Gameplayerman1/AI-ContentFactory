namespace ContentFactory.Core.Ideas;

public sealed class IdeaValidationException : Exception
{
    public IdeaValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome del campo non valido (es. "Title"), utile per mapparlo su ModelState.</summary>
    public string Field { get; }
}