namespace ContentFactory.Core.Pipeline;

public sealed class JobValidationException : Exception
{
    public JobValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome del campo non valido (es. "TargetId").</summary>
    public string Field { get; }
}