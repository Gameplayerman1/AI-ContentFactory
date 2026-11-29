namespace ContentFactory.Core.Channels;

public sealed class ChannelValidationException : Exception
{
    public ChannelValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>
    /// Nome del campo non valido, utile per associare l'errore al ModelState.
    /// </summary>
    public string Field { get; }

    public static ChannelValidationException DuplicateName()
        => new(
            nameof(Channel.Name),
            "Esiste già un canale con questo nome su questa piattaforma.");
}