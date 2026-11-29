namespace ContentFactory.Core.Scripting;

public sealed class ScriptValidationException : Exception
{
    public ScriptValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome del campo non valido (es. "Title" o "Scenes[1].Narration"), utile per mapparlo su ModelState.</summary>
    public string Field { get; }
}