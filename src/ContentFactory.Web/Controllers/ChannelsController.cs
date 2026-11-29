using ContentFactory.Core.Channels;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class ChannelsController : Controller
{
    private static readonly string[] FormFields =
    {
        nameof(Channel.Name), nameof(Channel.Platform), nameof(Channel.Niche),
        nameof(Channel.Tone), nameof(Channel.Language)
    };

    private readonly ChannelService _channels;

    public ChannelsController(ChannelService channels)
    {
        _channels = channels;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await _channels.ListAsync(ct));

    [HttpGet]
    public IActionResult Create()
        => View("Form", new ChannelFormViewModel { Language = "it" });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ChannelFormViewModel model, CancellationToken ct)
    {
        if (model.Platform is null)
        {
            ModelState.AddModelError(nameof(model.Platform), "Seleziona una piattaforma.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            var channel = await _channels.CreateAsync(
                model.Name, model.Platform!.Value, model.Niche, model.Tone, model.Language, ct);

            TempData["Message"] = $"Canale \"{channel.Name}\" creato.";
            return RedirectToAction(nameof(Index));
        }
        catch (ChannelValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(id, ct);
        if (channel is null)
        {
            return NotFound();
        }

        return View("Form", new ChannelFormViewModel
        {
            Id = channel.Id,
            Name = channel.Name,
            Platform = channel.Platform,
            Niche = channel.Niche,
            Tone = channel.Tone,
            Language = channel.Language
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ChannelFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            var channel = await _channels.UpdateAsync(id, model.Name, model.Niche, model.Tone, model.Language, ct);

            TempData["Message"] = $"Canale \"{channel.Name}\" aggiornato.";
            return RedirectToAction(nameof(Index));
        }
        catch (ChannelValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct)
    {
        var channel = await _channels.SetActiveAsync(id, isActive, ct);

        TempData["Message"] = $"Canale \"{channel.Name}\" {(channel.IsActive ? "attivato" : "disattivato")}.";
        return RedirectToAction(nameof(Index));
    }
}