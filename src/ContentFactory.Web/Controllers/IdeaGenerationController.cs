using System.Text.RegularExpressions;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

// Propone idee con l'AI senza salvare nulla: il salvataggio avviene solo in Save, per le righe selezionate.
[NotFoundOnKeyNotFound]
public class IdeaGenerationController : Controller
{
    private static readonly string[] RequestFields =
    {
        nameof(IdeaProposalRequestViewModel.Count), nameof(IdeaProposalRequestViewModel.Hint)
    };

    // Campo dell'errore del servizio: "Ideas[2].Title" (indice tra le sole idee selezionate).
    private static readonly Regex SelectedIdeaField =
        new(@"^Ideas\[(?<index>\d+)\]\.(?<field>Title|Description)$", RegexOptions.Compiled);

    private readonly IdeaGenerationService _generation;
    private readonly IdeaService _ideas;
    private readonly ChannelService _channels;

    public IdeaGenerationController(
        IdeaGenerationService generation, IdeaService ideas, ChannelService channels)
    {
        _generation = generation;
        _ideas = ideas;
        _channels = channels;
    }

    [HttpGet]
    public async Task<IActionResult> Propose(int channelId, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(channelId, ct);
        if (channel is null)
        {
            return NotFound();
        }

        return View(new IdeaProposalRequestViewModel
        {
            ChannelId = channelId,
            Count = IdeaGenerationService.DefaultCount,
            Channel = channel
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Propose(IdeaProposalRequestViewModel model, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(model.ChannelId, ct);
        if (channel is null)
        {
            return NotFound();
        }

        model.Channel = channel;

        var countAlreadyReported = ModelState.TryGetValue(nameof(model.Count), out var entry) && entry.Errors.Count > 0;
        if (model.Count is null && !countAlreadyReported)
        {
            ModelState.AddModelError(nameof(model.Count), "Inserisci un numero.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var result = await _generation.ProposeAsync(channel.Id, model.Count!.Value, model.Hint, ct);

            return View("Review", new IdeaProposalReviewViewModel
            {
                ChannelId = channel.Id,
                Channel = channel,
                DiscardedCount = result.DiscardedCount,
                Rows = result.Proposals
                    .Select(p => new IdeaProposalRowViewModel { Title = p.Title, Description = p.Description })
                    .ToList()
            });
        }
        catch (IdeaValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, RequestFields);
            return View(model);
        }
        catch (TextGenerationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(IdeaProposalReviewViewModel model, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(model.ChannelId, ct);
        if (channel is null)
        {
            return NotFound();
        }

        model.Channel = channel;
        model.DiscardedCount = 0;

        // Si salva solo ciò che l'utente ha spuntato: per ogni riga si ricorda la posizione, per mappare gli errori.
        var selected = model.Rows
            .Select((row, index) => (Row: row, Index: index))
            .Where(x => x.Row.Selected)
            .ToList();

        if (selected.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Seleziona almeno un'idea da salvare.");
            return View("Review", model);
        }

        try
        {
            var result = await _ideas.CreateManyAsync(
                channel.Id,
                selected.Select(x => new IdeaDraft(x.Row.Title, x.Row.Description)).ToList(),
                ct);

            if (result.Created.Count == 0)
            {
                TempData["Error"] = "Nessuna idea salvata: quelle selezionate esistono già nel canale.";
            }
            else
            {
                TempData["Message"] = SavedMessage(result);
            }

            return RedirectToAction("Index", "Ideas", new { channelId = channel.Id });
        }
        catch (IdeaValidationException ex)
        {
            AddRowError(ex, selected.Select(x => x.Index).ToList());
            return View("Review", model);
        }
    }

    private void AddRowError(IdeaValidationException ex, IReadOnlyList<int> selectedRowIndexes)
    {
        var match = SelectedIdeaField.Match(ex.Field);

        if (match.Success
            && int.Parse(match.Groups["index"].Value) is var selectedIndex
            && selectedIndex < selectedRowIndexes.Count)
        {
            ModelState.AddModelError(
                $"Rows[{selectedRowIndexes[selectedIndex]}].{match.Groups["field"].Value}", ex.Message);
            return;
        }

        ModelState.AddModelError(string.Empty, ex.Message);
    }

    private static string SavedMessage(CreateManyResult result)
    {
        var saved = result.Created.Count == 1 ? "1 idea salvata" : $"{result.Created.Count} idee salvate";

        return result.SkippedDuplicates > 0
            ? $"{saved} ({result.SkippedDuplicates} già present{(result.SkippedDuplicates == 1 ? "e" : "i")}, non salvat{(result.SkippedDuplicates == 1 ? "a" : "e")})."
            : $"{saved}.";
    }
}
