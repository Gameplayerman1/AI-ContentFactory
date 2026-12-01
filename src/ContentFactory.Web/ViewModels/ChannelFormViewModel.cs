using ContentFactory.Core.Channels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContentFactory.Web.ViewModels;

public class ChannelFormViewModel
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public ChannelPlatform? Platform { get; set; }
    public string? Niche { get; set; }
    public string? Tone { get; set; }
    public string? Language { get; set; }

    // Contesto editoriale (facoltativo): vuoto = nessuna indicazione.
    public string? Audience { get; set; }
    public string? Guidelines { get; set; }
    public string? AvoidTopics { get; set; }

    /// <summary>Formato di generazione scelto (null = formato di sistema).</summary>
    public int? DefaultFormatId { get; set; }

    /// <summary>Formati attivi selezionabili. Riempito dal controller, mai letto dal form.</summary>
    [BindNever]
    public IReadOnlyList<FormatOption> FormatOptions { get; set; } = Array.Empty<FormatOption>();

    /// <summary>
    /// Formato già salvato sul canale ma non più utilizzabile (disattivato o non trovato).
    /// Resta selezionabile per non perdere il riferimento. Riempito dal controller.
    /// </summary>
    [BindNever]
    public FormatOption? UnusableStoredFormat { get; set; }
}

public sealed record FormatOption(int Id, string Label);
