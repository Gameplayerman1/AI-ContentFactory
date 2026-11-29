namespace ContentFactory.Core.Ai;

public sealed class TextGenerationException : Exception
{
    public TextGenerationException(string message)
        : base(message)
    {
    }

    public TextGenerationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}