using ContentFactory.Core.Channels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContentFactory.Web.ViewModels;

public class IdeaProposalRequestViewModel
{
    public int ChannelId { get; set; }

    /// <summary>Nullable: un campo vuoto viene segnalato dal controller con un messaggio in italiano.</summary>
    public int? Count { get; set; }

    public string? Hint { get; set; }

    /// <summary>Canale mostrato nella pagina. Riempito dal controller, mai letto dal form.</summary>
    [BindNever]
    public Channel? Channel { get; set; }
}

public class IdeaProposalReviewViewModel
{
    public int ChannelId { get; set; }

    public List<IdeaProposalRowViewModel> Rows { get; set; } = new();

    [BindNever]
    public Channel? Channel { get; set; }

    /// <summary>Proposte scartate perché non valide o duplicate (solo informativo).</summary>
    [BindNever]
    public int DiscardedCount { get; set; }
}

public class IdeaProposalRowViewModel
{
    /// <summary>Le proposte partono deselezionate: si salva solo ciò che l'utente spunta.</summary>
    public bool Selected { get; set; }

    public string? Title { get; set; }
    public string? Description { get; set; }
}
