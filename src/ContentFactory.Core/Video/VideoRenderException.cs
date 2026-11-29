namespace ContentFactory.Core.Video;

public sealed class VideoRenderException : Exception
{
    public VideoRenderException(string message)
        : base(message)
    {
    }

    public VideoRenderException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}