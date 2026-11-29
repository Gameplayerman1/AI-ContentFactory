using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class IdeasController : Controller
{
    private static readonly string[] FormFields = { nameof(Idea.Title), nameof(Idea.Description) };

    private readonly IdeaService _ideas;
    private readonly ChannelService _channels;

    public IdeasController(IdeaService ideas, ChannelService channels)
    {
        _ideas = ideas;
        _channels = channels;
    }

    public async Task<IActionResult> Index(int channelId, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(channelId, ct);
        if (channel is null)
        {
            return NotFound();
        }

        var ideas = await _ideas.ListByChannelAsync(channelId, ct);
        return View(new IdeaListViewModel(channel, ideas));
    }

    [HttpGet]
    public async Task<IActionResult> Create(int channelId, CancellationToken ct)
    {
        if (await _channels.GetAsync(channelId, ct) is null)
        {
            return NotFound();
        }

        return View("Form", new IdeaFormViewModel { ChannelId = channelId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(IdeaFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            await _ideas.CreateAsync(model.ChannelId, model.Title, model.Description, ct);

            TempData["Message"] = "Idea creata.";
            return RedirectToAction(nameof(Index), new { channelId = model.ChannelId });
        }
        catch (IdeaValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var idea = await _ideas.GetAsync(id, ct);
        if (idea is null)
        {
            return NotFound();
        }

        return View("Form", new IdeaFormViewModel
        {
            Id = idea.Id,
            ChannelId = idea.ChannelId,
            Title = idea.Title,
            Description = idea.Description
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, IdeaFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            var idea = await _ideas.UpdateAsync(id, model.Title, model.Description, ct);

            TempData["Message"] = "Idea aggiornata.";
            return RedirectToAction(nameof(Index), new { channelId = idea.ChannelId });
        }
        catch (IdeaValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, IdeaStatus status, CancellationToken ct)
    {
        var idea = await _ideas.GetAsync(id, ct);
        if (idea is null)
        {
            return NotFound();
        }

        try
        {
            await _ideas.SetStatusAsync(id, status, ct);
            TempData["Message"] = $"Stato aggiornato: {StatusLabels.Name(status)}.";
        }
        catch (IdeaValidationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Index), new { channelId = idea.ChannelId });
    }
}