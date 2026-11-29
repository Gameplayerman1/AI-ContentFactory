namespace ContentFactory.Core.Images;

public sealed class ImageGenerationException : Exception
{
    public ImageGenerationException(string message)
        : base(message)
    {
    }

    public ImageGenerationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}